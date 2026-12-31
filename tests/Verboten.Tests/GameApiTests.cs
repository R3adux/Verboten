using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Verboten.Tests
{
    public class GameApiTests
    {
        private static readonly string Managed = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Stationeers", "rocketstation_Data", "Managed"));

        public static TheoryData<string, string, string[]> Hooked => new TheoryData<string, string, string[]>
        {
            { "Assets.Scripts.Serialization.SaveHelper", "Save", new[] { "DirectoryInfo", "String", "Boolean", "CancellationToken" } },
            { "Assets.Scripts.Serialization.SaveHelper", "CopyToHeadSave", new[] { "String", "FileInfo" } },
            { "Assets.Scripts.Serialization.SaveHelper", "RenameStation", new[] { "String", "String" } },
            { "Assets.Scripts.Serialization.LoadHelper", "LoadGame", new[] { "String", "String" } },
            { "Assets.Scripts.Inventory.InventoryManager", "OnChatMessage", null },
            { "Assets.Scripts.Networking.NetworkManager", "ReceiveEvents", new string[0] },
            { "Assets.Scripts.Networking.NetworkManager", "HandleGeneralTraffic", new[] { "Int64", "Int32" } },
            { "Assets.Scripts.Networking.NetworkManager", "PlayerConnected", new[] { "Int64", "ConnectionMethod" } },
            { "Assets.Scripts.Networking.NetworkManager", "PlayerDisconnected", new[] { "Int64" } },
            { "Assets.Scripts.NetworkServer", "ClientDisconnected", new[] { "Int64" } },
            { "Assets.Scripts.NetworkServer", "VerifyConnection", new[] { "Int64", "VerifyPlayer" } },
            { "Assets.Scripts.NetworkServer", "Handshake", new[] { "Handshake" } },
            { "Assets.Scripts.Networking.DeferredMessageQueue", "Drain", new string[0] },
            { "Assets.Scripts.Networking.ChatMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.InteractionMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.AttackWithMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.CreateStructureMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.ConstructionCreationMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.MoveToSlotMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.SwapSlotsMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.MineAsteroidMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Networking.DestroyThingRequest", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Objects.Structure", "SetStructureData", new[] { "Quaternion", "UInt64", "Grid3", "Int32" } },
            { "OnServer", "Destroy", new[] { "Thing" } },
            { "Assets.Scripts.Objects.DynamicThing", "ResetInterpolation", new string[0] },
            { "Assets.Scripts.GridController", "LocalToWorld", new[] { "Grid3" } },
            { "Assets.Scripts.Networking.AnnounceMessage", "Display", new[] { "String" } },
            { "Explosion", "DamageThing", new[] { "Thing", "Vector3", "Single" } },
            { "Explosion", "Explode", new[] { "Single", "Vector3", "Single", "Single", "Boolean" } },
            { "TerrainSystem.Vein", "TryMineServer", new[] { "Vector3Int", "Ore&", "Vector3" } },
            { "TerrainSystem.Vein", "GetMinableWorldPosition", new[] { "Int32" } },
            { "Assets.Scripts.Util.ExtensionMethods", "FloorToInt", new[] { "Vector3" } },
            { "Objects.Electrical.HorizontalQuarry", "MineVoxelTerrain", new[] { "Vector3", "Single" } },
            { "Assets.Scripts.Objects.SpawnPoint", "GetSafePoint", new[] { "Vector3", "Vector3", "Boolean" } },
            { "StartLocationData", "GetSpawnRadius", new string[0] },
            { "StartLocationData", "WorldPosition", new string[0] },
            { "Assets.Scripts.Client", "Disconnect", new string[0] },
            { "Assets.Scripts.Objects.Constructor", "SpawnConstruct", new[] { "CreateStructureInstance" } },
            { "Assets.Scripts.GridController", "WorldToLocal", new[] { "Vector3" } },
            { "OnServer", "SetCustomName", new[] { "Thing", "String" } },
            { "Assets.Scripts.OwnerMessage", "Deserialize", new[] { "RocketBinaryReader" } },
            { "Assets.Scripts.Objects.Thing", "ProcessOwnerUpdate", new[] { "RocketBinaryReader" } },
            { "Assets.Scripts.Networking.NetworkMessages+FireProjectileMessage", "Process", new[] { "Int64" } },
            { "Assets.Scripts.Objects.Items.RoadFlare", "OnAtmosphericTick", new string[0] },
            { "Assets.Scripts.Objects.Items.Ice", "get_CanMelt", new string[0] },
            { "Assets.Scripts.Objects.Items.Jetpack", "OnAtmosphericTick", new string[0] },
            { "Assets.Scripts.Objects.Entities.Human", "DropHeldItems", new string[0] },
            { "Assets.Scripts.RoomController", "GetRoom", new[] { "Vector3" } },
            { "Objects.Electrical.MicrowavePylon", "InteractWith", new[] { "Interactable", "Interaction", "Boolean" } },
            { "DeliveryPayload", "OnDeploy", new string[0] },
            { "Objects.Rockets.OrbitalLaunchMountPayload", "IsClearOfStructures", new[] { "Vector3", "Bounds" } },
            { "Objects.Rockets.RocketAvionicsDevice", "SetTargetDestination", new[] { "SpaceMapNode" } },
            { "Objects.Rockets.Rocket", "EvaluateLaunchOrLandState", new string[0] },
            { "Objects.Rockets.Rocket", "ChangeTarget", new[] { "SpaceMapNode" } },
            { "Objects.Rockets.Log.RocketLog", "Append", new[] { "RocketEvent" } },
        };

        [SkippableTheory]
        [MemberData(nameof(Hooked))]
        public void HookTargetExists(string typeName, string method, string[] parameters)
        {
            using var context = Load();
            var type = context.Assembly.GetType(typeName);
            Assert.True(type != null, $"Type {typeName} no longer exists in the game.");

            var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(m => m.Name == method).ToList();
            Assert.True(candidates.Count > 0, $"{typeName}.{method} no longer exists in the game.");
            if (parameters == null) return;

            bool match = candidates.Any(m => m.GetParameters().Select(p => p.ParameterType.Name).SequenceEqual(parameters));
            Assert.True(match, $"{typeName}.{method}({string.Join(", ", parameters)}) changed. Now: " +
                string.Join(" | ", candidates.Select(m => "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name)) + ")")));
        }

        public static TheoryData<string, string, string> Members => new TheoryData<string, string, string>
        {
            { "Assets.Scripts.Networking.NetworkManager", "Instance", "NetworkManager" },
            { "Assets.Scripts.Networking.NetworkManager", "rakNet", "RakPeerInstance" },
            { "Assets.Scripts.Networking.NetworkManager", "NetworkRole", "NetworkRole" },
            { "Assets.Scripts.Networking.NetworkMessages+VerifyPlayer", "OwnerConnectionId", "Int64" },
            { "Assets.Scripts.Networking.NetworkMessages+VerifyPlayer", "ClientId", "UInt64" },
            { "Assets.Scripts.Networking.NetworkMessages+VerifyPlayer", "ClientConnectionMethod", "ConnectionMethod" },
            { "Assets.Scripts.Networking.NetworkMessages+VerifyPlayer", "Name", "String" },
            { "Assets.Scripts.Client", "ClientId", "UInt64" },
            { "Assets.Scripts.Client", "connectionId", "Int64" },
            { "Assets.Scripts.Client", "IsHost", "Boolean" },
            { "Assets.Scripts.Client", "state", "ClientState" },
            { "Assets.Scripts.Client", "bytesSent", "Int32" },
            { "Assets.Scripts.NetworkServer", "JoiningClients", "Queue`1" },
            { "NetworkBase", "Clients", "List`1" },
            { "NetworkBase", "IsPaused", "Boolean" },
            { "Assets.Scripts.Networking.NetworkMessages+Handshake", "ConnectionId", "Int64" },
            { "Assets.Scripts.Networking.NetworkMessages+Handshake", "LoadingState", "String" },
            { "Assets.Scripts.Networking.NetworkMessages+Handshake", "LoadingProgress", "Byte" },
            { "Assets.Scripts.OcclusionManager", "AllDynamicThings", "ConcurrentDensePool`1" },
            { "Assets.Scripts.Networking.ChatMessage", "HumanId", "Int64" },
            { "Assets.Scripts.Networking.ChatMessage", "DisplayName", "String" },
            { "Assets.Scripts.Networking.ChatMessage", "ChatText", "String" },
            { "Assets.Scripts.Networking.AnnounceMessage", "AnnounceText", "String" },
            { "Assets.Scripts.GridController", "World", "GridController" },
            { "Assets.Scripts.Networking.CreateStructureMessage", "CreatorSteamId", "UInt64" },
            { "Assets.Scripts.Networking.ConstructionCreationMessage", "OwnerClientId", "UInt64" },
            { "Assets.Scripts.Objects.Thing", "OwnerClientId", "UInt64" },
            { "Assets.Scripts.Objects.Thing", "RootParentHuman", "Human" },
            { "Assets.Scripts.Objects.Entity", "State", "EntityState" },
            { "Assets.Scripts.Objects.RobotMining", "AllRobots", "List`1" },
            { "WorldManager", "GameMode", "GameMode" },
            { "RoundRobinStartLocationData", "Locations", "List`1" },
            { "Assets.Scripts.Atmospherics.Atmosphere", "WorldPosition", "Vector3" },
            { "Assets.Scripts.Networks.CableNetwork", "CableList", "List`1" },
            { "Networks.StructureNetwork", "StructureList", "List`1" },
            { "Referencable", "Referencables", "Dictionary`2" },
            { "Assets.Scripts.Objects.Structure", "AllStructurePrefabs", "List`1" },
            { "Assets.Scripts.Networking.ThingRenameMessage", "ThingId", "Int64" },
            { "Assets.Scripts.Networking.ThingRenameMessage", "ThingName", "String" },
            { "Assets.Scripts.Objects.Entities.Human", "AllHumans", "List`1" },
            { "Assets.Scripts.Objects.RobotMining", "TargetMinable", "Nullable`1" },
            { "Assets.Scripts.Objects.TargetMinableData", "Vein", "Vein" },
            { "Assets.Scripts.Objects.TargetMinableData", "MinableIndex", "Int32" },
            { "Assets.Scripts.Networking.NetworkMessages+FireProjectileMessage", "Origin", "Vector3" },
            { "Assets.Scripts.Networking.NetworkMessages+FireProjectileMessage", "Velocity", "Vector3" },
            { "Assets.Scripts.Networking.EntityStateMessage", "ThingId", "Int64" },
            { "Assets.Scripts.Networking.RespawnMessage", "HumanId", "UInt64" },
            { "Assets.Scripts.Networking.RelinquishControlMessage", "HumanId", "UInt64" },
            { "Assets.Scripts.Networking.HumanIdentityMessage", "HumanId", "Int64" },
            { "Assets.Scripts.Networking.AnimationEmoteMessage", "HumanNetId", "Int64" },
            { "Assets.Scripts.Networking.ChatStatusMessage", "HumanId", "Int64" },
            { "Util.Commands.ServerRunCommandMessage", "Command", "String" },
            { "Assets.Scripts.Objects.Entities.Human", "LocalHuman", "Human" },
            { "Assets.Scripts.Objects.Entities.Human", "AllButPlayerImmune", "LayerMask" },
            { "Assets.Scripts.Objects.Entities.Human", "MasterCollider", "CapsuleCollider" },
            { "Assets.Scripts.RoomController", "World", "RoomController" },
            { "Assets.Scripts.DynamicBodyBag", "PlayersDisplayName", "String" },
            { "Assets.Scripts.DynamicBodyBag", "BrainSlot", "Slot" },
            { "Assets.Scripts.Objects.Items.Brain", "ClientId", "UInt64" },
            { "Assets.Scripts.Objects.Thing", "CanPickup", "Boolean" },
            { "Objects.Electrical.MicrowavePylon", "Target", "MicrowavePylon" },
            { "Assets.Scripts.Objects.Thing", "OnOff", "Boolean" },
            { "Assets.Scripts.Objects.Interactable", "Action", "InteractableType" },
            { "Assets.Scripts.Objects.DynamicThing", "ParentSlot", "Slot" },
            { "Assets.Scripts.Objects.DynamicThing", "RigidBody", "Rigidbody" },
            { "Objects.Rockets.Rocket", "CurrentNode", "SpaceMapNode" },
            { "Objects.Rockets.Rocket", "CurrentTransit", "NodeTransit" },
            { "Objects.Rockets.Rocket", "Progress", "Single" },
            { "Objects.Rockets.Rocket", "RocketState", "RocketState" },
            { "Objects.Rockets.Rocket", "RocketNetwork", "RocketNetwork" },
            { "Networks.RocketNetwork", "Internals", "List`1" },
            { "Assets.Scripts.Serialization.NodeTransit", "From", "SpaceMapNode" },
            { "Assets.Scripts.Serialization.NodeTransit", "Destination", "SpaceMapNode" },
            { "Objects.Rockets.SpaceMapNode", "Owner", "ISpaceMapNodeOwner" },
            { "Objects.Rockets.SpaceMapNode", "NodeType", "NodeType" },
        };

        [SkippableFact]
        public void ServerOnlyMessages_AreFoundByName()
        {
            using var context = Load();
            var serialisable = context.Assembly.GetType("UnityEngine.Networking.IMessageSerialisable");
            Assert.True(serialisable != null, "IMessageSerialisable no longer exists in the game.");
            Type[] types;
            try { types = context.Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            foreach (string name in Verboten.Core.MessageRules.ServerOnly)
            {
                var matches = types.Where(t => t.Name == name && !t.IsAbstract && serialisable.IsAssignableFrom(t)).ToList();
                Assert.True(matches.Count == 1, $"{matches.Count} message types are called {name}.");
                var read = matches[0].GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(m => m.Name == "Deserialize" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "RocketBinaryReader");
                Assert.True(read.Count() == 1, $"{name} has no Deserialize of its own.");
            }
        }

        [SkippableFact]
        public void RoadFlare_HasItsOwnAtmosphereTick()
        {
            using var context = Load();
            var flare = context.Assembly.GetType("Assets.Scripts.Objects.Items.RoadFlare");
            Assert.True(flare != null, "RoadFlare no longer exists in the game.");
            Assert.NotNull(flare.GetMethod("OnAtmosphericTick", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null));
        }

        [SkippableTheory]
        [InlineData("Assets.Scripts.Objects.Pipes.FurnaceBase", true)]
        [InlineData("Assets.Scripts.Objects.Electrical.StirlingEngine", true)]
        [InlineData("Assets.Scripts.Objects.Electrical.CircuitHousing", true)]
        [InlineData("Assets.Scripts.Objects.Weapons.Grenade", false)]
        [InlineData("Assets.Scripts.Objects.Items.Dynamite", false)]
        [InlineData("Assets.Scripts.Objects.Items.ItemExplosive", false)]
        [InlineData("Assets.Scripts.Objects.Items.GasCanister", false)]
        [InlineData("Assets.Scripts.Objects.DynamicGasCanister", false)]
        public void ExplosionSource_IsDeviceOrNot(string typeName, bool isDevice)
        {
            using var context = Load();
            var type = context.Assembly.GetType(typeName);
            var structure = context.Assembly.GetType("Assets.Scripts.Objects.Structure");
            Assert.True(type != null, $"Type {typeName} no longer exists in the game.");
            Assert.Equal(isDevice, type.IsSubclassOf(structure));
        }

        [SkippableTheory]
        [InlineData("Assets.Scripts.Objects.Electrical.Autolathe")]
        [InlineData("Assets.Scripts.Objects.Flag")]
        [InlineData("Assets.Scripts.Objects.Entity")]
        [InlineData("Assets.Scripts.Objects.RobotMining")]
        [InlineData("Reagents.Steel")]
        [InlineData("Networks.INetworkedStructure")]
        [InlineData("Assets.Scripts.Objects.Electrical.FixedBeacon")]
        [InlineData("Assets.Scripts.Objects.Items.RoadFlare")]
        [InlineData("Assets.Scripts.Objects.Items.DisposableCardboardBox")]
        [InlineData("Assets.Scripts.Objects.Items.SanitationStack")]
        [InlineData("Assets.Scripts.Objects.Items.LiquidVacuum")]
        [InlineData("Assets.Scripts.Objects.Clothing.SuitBase")]
        [InlineData("Injector")]
        [InlineData("IPayloadMount")]
        [InlineData("Objects.Rockets.LaunchMount")]
        [InlineData("Objects.Rockets.Log.RocketEvents.RocketLandAbortedEvent")]
        public void TypeExists(string typeName)
        {
            using var context = Load();
            Assert.True(context.Assembly.GetType(typeName) != null, $"Type {typeName} no longer exists in the game.");
        }

        [SkippableTheory]
        [MemberData(nameof(Members))]
        public void MemberExists(string typeName, string member, string expectedType)
        {
            using var context = Load();
            var type = context.Assembly.GetType(typeName);
            Assert.True(type != null, $"Type {typeName} no longer exists in the game.");
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var field = type.GetField(member, all);
            var property = type.GetProperty(member, all);
            string actual = field?.FieldType.Name ?? property?.PropertyType.Name;
            Assert.True(actual != null, $"{typeName}.{member} no longer exists in the game.");
            Assert.Equal(expectedType, actual);
        }

        [SkippableFact]
        public void FirstChatParameterIsTheText()
        {
            using var context = Load();
            var m = context.Assembly.GetType("Assets.Scripts.Inventory.InventoryManager")
                .GetMethod("OnChatMessage", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);
            Assert.NotNull(m);
            Assert.Equal("String", m.GetParameters()[0].ParameterType.Name);
        }

        private sealed class GameContext : IDisposable
        {
            public MetadataLoadContext Context;
            public Assembly Assembly;
            public void Dispose() => Context.Dispose();
        }

        private static GameContext Load()
        {
            Skip.IfNot(File.Exists(Path.Combine(Managed, "Assembly-CSharp.dll")), $"Game not found at {Managed}");
            var paths = Directory.GetFiles(Managed, "*.dll");
            var context = new MetadataLoadContext(new PathAssemblyResolver(paths), "mscorlib");
            return new GameContext { Context = context, Assembly = context.LoadFromAssemblyPath(Path.Combine(Managed, "Assembly-CSharp.dll")) };
        }
    }
}
