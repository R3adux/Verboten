using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Verboten.Core;
using Xunit;
using Xunit.Abstractions;

namespace Verboten.Tests
{
    public class MessageReadTests
    {
        private readonly ITestOutputHelper _out;
        public MessageReadTests(ITestOutputHelper output) => _out = output;

        private static readonly Dictionary<string, (string Does, string Why)> Reviewed = new Dictionary<string, (string, string)>
        {
            ["CreateThing"] = ("Debug.LogError, Object.op_Equality, Prefab.Find, Thing.Create",
                "creates a thing – only the server sends it: refused, the sender is disconnected (MessageRules.ServerOnly)"),
            ["GameMetaData"] = ("ConsoleWindow.Print, GameManager.set_GameState, NetworkClient.set_JoinBytesUntilUpdate, " +
                                "NetworkClient.set_JoinPackageTotalBytes, sets NetworkClient.ConnectionId, " +
                                "sets NetworkClient.JoinPackageBytes, sets NetworkClient.ThingCount",
                "changes the state of the game – only the server sends it: refused"),
            ["Interact"] = ("AsyncUniTaskVoidMethodBuilder.Create, AsyncUniTaskVoidMethodBuilder.Start, " +
                            "AsyncUniTaskVoidMethodBuilder.get_Task, Interactable.UpdateDisplay, Interactable.get_State, " +
                            "NetworkManager.get_IsServer, NetworkServer.SendToClients, Object.op_Equality, Object.op_Implicit, " +
                            "Thing.Find, Thing.InteractWith, Thing.PreventInteraction, UniTaskVoid.Forget, sets MessageBase`1._Singleton",
                "uses any thing, past every check – only the server sends it: refused"),
            ["UpdatePauseMessage"] = ("Action`1.Invoke", "pauses the game – only the server sends it: refused"),
            ["OwnerMessage"] = ("Thing.Find, Thing.ProcessOwnerUpdate",
                "moves a thing – each player may move only their own character and its vehicle (Protection.OwnerUpdateChecked)"),
            ["TakeControlMessage"] = ("ConsoleWindow.Print, Human.SetPhysicsOnControl, Thing.Find, Thing.get_DisplayName",
                "a line in the server console, and a character's physics switched on (as when someone takes control of it) – " +
                "changes nothing in a claim"),
            ["DisconnectClient"] = ("NetworkClient.Disconnect, NetworkManager.get_IsClient, UniTaskVoid.Forget",
                "acts only in a player's game, never on the server (NetworkManager.IsClient)"),
            ["VerifyPlayerRequest"] = ("ConsoleWindow.Print", "a line in the server console"),
            ["LogicActionMessage"] = ("Network.GetDataTypeForNetworkSend", "looks up in a fixed table how a logic value is sent"),
            ["LogicConditionMessage"] = ("Network.GetDataTypeForNetworkSend", "the same"),
            ["SetLogicValueMessage"] = ("Network.GetDataTypeForNetworkSend", "the same"),
        };

        [SkippableFact]
        public void RealGame_MessagesOnlyActWhereReviewed()
        {
            string path = Path.Combine(GameApiTestsPaths.Managed, "Assembly-CSharp.dll");
            Skip.IfNot(File.Exists(path), "Game not found");
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(GameApiTestsPaths.Managed);
            using var game = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = resolver });

            var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
            int messages = 0;
            foreach (var type in game.MainModule.GetTypes())
            {
                if (type.IsAbstract || type.IsInterface || !IsMessage(type)) continue;
                messages++;
                var read = type.Methods.FirstOrDefault(m => m.Name == "Deserialize" && m.HasBody && m.Parameters.Count == 1
                                                            && m.Parameters[0].ParameterType.Name == "RocketBinaryReader");
                if (read == null) continue;
                var does = new SortedSet<string>(Effects(read, type, new HashSet<string>(), 0), StringComparer.Ordinal);
                if (does.Count > 0) found[type.Name] = string.Join(", ", does);
            }

            var unreviewed = found.Where(f => !Reviewed.TryGetValue(f.Key, out var r) || r.Does != f.Value)
                                  .Select(f => $"{f.Key}: {f.Value}").ToList();
            foreach (var gone in Reviewed.Keys.Where(k => !found.ContainsKey(k)))
                _out.WriteLine($"Only reads now (can be removed from the list): {gone}");
            Assert.True(messages > 100, $"Only {messages} message types found – the scan is broken.");
            Assert.True(unreviewed.Count == 0, $"{unreviewed.Count} message(s) do more than read – review them in the game code:\n" +
                                               string.Join("\n", unreviewed));
        }

        [Fact]
        public void ServerOnly_AreTheRefusedOnes()
        {
            var refused = Reviewed.Where(r => r.Value.Why.Contains("only the server sends it")).Select(r => r.Key).OrderBy(n => n);
            Assert.Equal(refused, MessageRules.ServerOnly.OrderBy(n => n));
        }

        private static IEnumerable<string> Effects(MethodDefinition method, TypeDefinition message, HashSet<string> seen, int depth)
        {
            if (!method.HasBody || !seen.Add(method.FullName)) yield break;
            foreach (var i in method.Body.Instructions)
            {
                if (i.OpCode.Code == Code.Stsfld && i.Operand is FieldReference field && IsGame(field.DeclaringType))
                {
                    yield return $"sets {field.DeclaringType.Name}.{field.Name}";
                    continue;
                }
                if (i.OpCode.Code == Code.Calli) { yield return "an indirect call"; continue; }
                if (!(i.Operand is MethodReference called) || (i.OpCode.FlowControl != FlowControl.Call && i.OpCode.Code != Code.Newobj))
                    continue;
                string effect = Classify(called, message, out var follow);
                if (effect != null) yield return effect;
                else if (follow != null && depth < 8)
                    foreach (var deeper in Effects(follow, message, seen, depth + 1)) yield return deeper;
            }
        }

        private static string Classify(MethodReference called, TypeDefinition message, out MethodDefinition follow)
        {
            follow = null;
            var owner = called.DeclaringType.GetElementType();
            string name = $"{owner.Name}.{called.Name}";
            if (!IsGame(owner))
            {
                var resolved = Resolve(owner);
                if (resolved?.BaseType?.FullName == "System.MulticastDelegate") return name;
                string assembly = owner.Scope?.Name ?? "";
                if (assembly == "mscorlib" || assembly == "netstandard" || assembly.StartsWith("System", StringComparison.Ordinal)) return null;
                return assembly.StartsWith("UnityEngine", StringComparison.Ordinal) && resolved?.IsValueType == true ? null : name;
            }
            if (owner.Name == "RocketBinaryReader") return null;
            var def = Resolve(called);
            if (def == null) return name;
            if (IsSameOrBase(def.DeclaringType, message) || def.DeclaringType.IsValueType) { follow = def; return null; }
            bool reads = def.IsConstructor || def.Name.StartsWith("Read", StringComparison.Ordinal)
                                           || def.Name.StartsWith("Deserialize", StringComparison.Ordinal);
            if (reads && !IsWorldObject(def.DeclaringType)) { follow = def; return null; }
            return name;
        }

        private static bool IsGame(TypeReference type) => type.Scope?.MetadataScopeType == MetadataScopeType.ModuleDefinition;

        private static bool IsMessage(TypeDefinition type)
        {
            for (var t = type; t != null; t = Resolve(t.BaseType))
                if (t.Interfaces.Any(i => i.InterfaceType.Name == "IMessageSerialisable")) return true;
            return false;
        }

        private static bool IsSameOrBase(TypeDefinition candidate, TypeDefinition message)
        {
            for (var t = message; t != null; t = Resolve(t.BaseType))
                if (t.FullName == candidate.FullName) return true;
            return false;
        }

        private static bool IsWorldObject(TypeDefinition type)
        {
            for (var t = type; t != null; t = Resolve(t.BaseType))
                if (t.FullName == "UnityEngine.Object") return true;
            return false;
        }

        private static TypeDefinition Resolve(TypeReference type)
        {
            if (type == null) return null;
            try { return type.Resolve(); } catch (AssemblyResolutionException) { return null; }
        }

        private static MethodDefinition Resolve(MethodReference method)
        {
            try { return method.Resolve(); } catch (AssemblyResolutionException) { return null; }
        }
    }
}
