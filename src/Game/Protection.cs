using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Protection
    {
        private const string Target = "IMessageProcessable.Process";
        private const int MaxNetworkMembers = 5000;

        private static readonly Dictionary<object, SenderContext.RemoteIdentity> LastSenders =
            new Dictionary<object, SenderContext.RemoteIdentity>();

        public static void Register()
        {
            Hooks.AddMany(Hooks.Kind.Protection, "Protect claims from other players' actions", Target,
                FindMessageProcessors, typeof(Protection), nameof(Gate),
                "InteractionMessage.Process", "AttackWithMessage.Process", "CreateStructureMessage.Process",
                "ConstructionCreationMessage.Process", "MoveToSlotMessage.Process", "SwapSlotsMessage.Process",
                "MineAsteroidMessage.Process", "DestroyThingRequest.Process", "AddGasCommand.Process",
                "FireProjectileMessage.Process");
            Hooks.AddMany(Hooks.Kind.Protection, "Refuse messages only the server sends", "Deserialize (server-only messages)",
                FindServerOnlyReaders, typeof(Protection), nameof(ServerOnlyPrefix),
                "CreateThing.Deserialize", "Interact.Deserialize", "UpdatePauseMessage.Deserialize", "GameMetaData.Deserialize");
            Hooks.Add(Hooks.Kind.Protection, "Players move only their own character and vehicle", "OwnerMessage.Deserialize",
                () => AccessTools.Method(typeof(OwnerMessage), "Deserialize", new[] { typeof(RocketBinaryReader) }),
                typeof(Protection), transpiler: nameof(OwnerMessageTranspiler));
        }

        private static IEnumerable<MethodBase> FindMessageProcessors()
        {
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Thing).Assembly))
            {
                if (type == null || type.IsAbstract || type.IsInterface || type.ContainsGenericParameters) continue;
                if (!typeof(IMessageProcessable).IsAssignableFrom(type) || type == typeof(ChatMessage)) continue;
                var process = type.GetMethod("Process", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(long) }, null);
                if (process != null && !process.IsAbstract && process.GetMethodBody() != null) yield return process;
            }
        }

        private static IEnumerable<MethodBase> FindServerOnlyReaders()
        {
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Thing).Assembly))
            {
                if (type == null || type.IsAbstract || type.IsInterface || type.ContainsGenericParameters) continue;
                if (Array.IndexOf(MessageRules.ServerOnly, type.Name) < 0 || !typeof(UnityEngine.Networking.IMessageSerialisable).IsAssignableFrom(type)) continue;
                var read = type.GetMethod("Deserialize", BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(RocketBinaryReader) }, null);
                if (read != null && read.GetMethodBody() != null) yield return read;
            }
        }

        private static bool ServerOnlyPrefix(object __instance)
        {
            if (!NetworkManager.IsServer || SenderContext.CurrentOrigin != SenderContext.Origin.Network) return true;
            try
            {
                SenderContext.TryGetSender(out var sender);
                var client = Client.Find(SenderContext.CurrentConnection);
                KickCheater(client, sender?.SteamId ?? client?.ClientId ?? 0, __instance?.GetType().Name ?? "?");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Could not disconnect the sender of {__instance?.GetType().Name}: {ex}");
            }
            return false;
        }

        private static IEnumerable<CodeInstruction> OwnerMessageTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            var check = AccessTools.Method(typeof(Protection), nameof(OwnerUpdateChecked));
            int replaced = 0;
            foreach (var ci in list)
            {
                if ((ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call) || !(ci.operand is MethodInfo m)) continue;
                if (m.Name != nameof(Thing.ProcessOwnerUpdate) || m.DeclaringType != typeof(Thing)) continue;
                var parameters = m.GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType != typeof(RocketBinaryReader)) continue;
                ci.opcode = OpCodes.Call;
                ci.operand = check;
                replaced++;
            }
            if (replaced == 0) throw new Hooks.PatternException("OwnerMessage.Deserialize changed: no ProcessOwnerUpdate call found");
            return list;
        }

        public static void OwnerUpdateChecked(Thing thing, RocketBinaryReader reader)
        {
            if (MayOwnerUpdate(thing)) thing.ProcessOwnerUpdate(reader);
        }

        private static bool MayOwnerUpdate(Thing thing)
        {
            if (!NetworkManager.IsServer || SenderContext.CurrentOrigin != SenderContext.Origin.Network || !SenderContext.Ready) return true;
            try
            {
                SenderContext.TryGetSender(out var sender);
                if (sender != null)
                {
                    if (thing is Human h)
                    {
                        ulong owner = Identity.SteamIdOf(h);
                        if (owner == sender.SteamId || owner == 0) return true;
                    }
                    else
                    {
                        var me = SenderContext.CharacterOf(sender.SteamId);
                        if (me != null && me.ParentSlot?.Parent == thing) return true;
                    }
                }
                var client = Client.Find(SenderContext.CurrentConnection);
                if (sender == null)
                {
                    Plugin.Log.LogDebug($"Ignored movement data for {Claim.CleanName(thing?.DisplayName) ?? "?"} (#{thing?.ReferenceId ?? 0}) " +
                                        "from a connection without a checked identity.");
                    return false;
                }
                WarnRarely(sender.SteamId, $"Ignored movement data from {Identity.NameOf(client)} ({sender.SteamId}) " +
                    $"for {Claim.CleanName(thing?.DisplayName) ?? "?"} (#{thing?.ReferenceId ?? 0}), which is not theirs – only a manipulated client sends that.");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Movement data check failed (ignored the data): {ex}");
                return false;
            }
        }

        private static bool Gate(object __instance)
        {
            if (!NetworkManager.IsServer) return true;
            var origin = SenderContext.CurrentOrigin;
            if (origin == SenderContext.Origin.Local) return true;
            try
            {
                SenderContext.RemoteIdentity sender = null;
                if (origin == SenderContext.Origin.Network)
                {
                    SenderContext.TryGetSender(out sender);
                    LastSenders[__instance] = sender;
                }
                else LastSenders.TryGetValue(__instance, out sender);

                var info = MessageInfo.For(__instance.GetType());
                if (info.Rule.Check == MessageRules.Check.Skip) return true;

                ulong actor = sender?.SteamId ?? 0;
                Client client = sender != null ? Client.Find(sender.Connection) : null;
                if (sender != null)
                {
                    info.CorrectCreator(__instance, actor);
                    if (Identity.IsProvenAdmin(actor)) return true;
                }

                if (info.Rule.Cheat == MessageRules.Cheat.Never)
                {
                    if (origin == SenderContext.Origin.Network) KickCheater(client, actor, info.Name);
                    return false;
                }
                if ((info.Rule.Cheat == MessageRules.Cheat.VanillaCheat || info.IsAuthoring(__instance)) && !World.IsCreative)
                {
                    Notify.Chat(actor, L.T("cheats.disabled"));
                    Plugin.Log.LogInfo($"Blocked cheat {info.Name} from {Identity.NameOf(client)} ({actor}).");
                    return false;
                }
                if (info.Rule.Flight && info.IsImplausibleShot(__instance, actor != 0 ? SenderContext.CharacterOf(actor) : null))
                {
                    WarnRarely(actor, $"Blocked {info.Name} from {Identity.NameOf(client)} ({actor}): the shot does not come " +
                                      "from their gun (start or speed) – only a manipulated client sends that.");
                    return false;
                }

                if (info.Rule.SelfOnly)
                {
                    if (sender == null || info.IsAboutSelf(__instance, actor)) return true;
                    SelfOnlyDenied(client, actor, info);
                    return false;
                }

                if (info.ReferencesFlare(__instance)) return false;

                if (info.ReferencesMarker(__instance))
                {
                    Notify.Chat(actor, L.T("marker.locked"));
                    return false;
                }

                if (!Plugin.Settings.BuildingInLandingZone.Value && info.TouchesLandingZone(__instance, World.LandingZones()))
                {
                    LandingZoneDenied(client, actor, info);
                    return false;
                }

                var index = Plugin.Store.Index;
                if (index.Count == 0) return true;

                var actorHuman = actor != 0 ? SenderContext.CharacterOf(actor) : null;
                ulong rightsOf = Pins.IsLocked(actor) ? 0 : actor;
                var refined = Refine(__instance, actor, actorHuman);
                if (refined != null) info = info.With(refined);
                var blocking = info.FindBlocking(__instance, index, rightsOf, actorHuman);
                if (blocking == null)
                {
                    if (refined == null && info.Rule.ActorZone && !info.Rule.Flight && sender != null) Throws.Thrown(info.FirstId(__instance), actor, actorHuman);
                    return true;
                }

                if (sender == null)
                {
                    Plugin.Log.LogInfo(origin == SenderContext.Origin.Deferred
                        ? $"Blocked postponed {info.Name} in {blocking.DisplayName}: sender unknown."
                        : $"Blocked {info.Name} in {blocking.DisplayName}: the connection has no checked identity " +
                          "(a player who was just disconnected, or one still joining).");
                    return false;
                }
                ShowTrueState(__instance);
                Denied(client, actor, actorHuman, blocking, info);
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Protection check failed for {__instance?.GetType().Name} (blocked): {ex}");
                return Plugin.Store.Index.Count == 0;
            }
        }

        private static MessageRules.Rule Refine(object msg, ulong actor, Human actorHuman)
        {
            if (msg is InteractionMessage m)
            {
                if (m.InteractWith)
                {
                    var target = Thing.Find(m.DestinationId);
                    var part = PartOf(target, m.InteractionId);
                    if (part == null) return null;
                    var pressedRule = Pressed(target, part, part.State == 0 ? 1 : 0, actorHuman);
                    if (pressedRule != null) return pressedRule;
                    if (GetsUp(part, actor) || BoardsAgain(target, part, actor)) return MessageRules.OwnSeat;
                    var hand = SlotOf(Thing.Find(m.SourceId), m.SourceSlotId);
                    if (Drops.ByClick(target, part, hand)) return MessageRules.LikeDropping;
                    return ClickMovesItems(target, part, hand, actor) ? MessageRules.ContainerClick : null;
                }
                var pressed = Thing.Find(m.SourceId);
                return Pressed(pressed, PartOf(pressed, m.InteractionId), m.State, actorHuman);
            }
            if (msg is RequestInteractionToServer r)
            {
                var thing = Thing.Find(r.InteractThingId);
                return Pressed(thing, PartOf(thing, r.InteractionId), r.NewState, actorHuman);
            }
            if (msg is AttackWithMessage a)
            {
                var user = Thing.Find(a.AttackParentId);
                var tool = SlotOf(user, a.ActiveHandSlotId)?.Get();
                var target = Thing.Find(a.TargetId) as DynamicThing;
                if (tool is IWelder && target is Ice) return MessageRules.Hazard;
                if (tool is WeldingTorch) return MessageRules.Weld;
                bool carried = actorHuman != null && target != null && !(target is Human) && target.RootParentHuman == actorHuman;
                return carried && Drops.ByTool(target, tool, SlotOf(user, a.OffHandSlotId)) ? MessageRules.LikeDropping : null;
            }
            if (msg is RequestUseItemToServer u)
            {
                var parent = Thing.Find(u.ParentReferenceId);
                var item = SlotOf(parent, u.ActiveHandSlotId)?.Get();
                if (item == null) return null;
                if (IsHazard(item)) return MessageRules.Hazard;
                bool ownHand = actorHuman != null && parent == actorHuman;
                return ownHand && IsSelfUse(item) && !Drops.ByUse(item, actorHuman) ? null : MessageRules.LikeDropping;
            }
            if (msg is SwapSlotsMessage s) return Drops.BySwap(s) ? MessageRules.LikeDropping : null;
            if (msg is MoveToSlotMessage t) return Drops.ByMove(t) ? MessageRules.LikeDropping : null;
            return msg is DestroyThingRequest ? MessageRules.LikeDropping : null;
        }

        internal static Slot SlotOf(Thing thing, int index) =>
            thing?.Slots != null && index >= 0 && index < thing.Slots.Count ? thing.Slots[index] : null;

        private static Interactable PartOf(Thing thing, int index) =>
            thing?.Interactables != null && index >= 0 && index < thing.Interactables.Count ? thing.Interactables[index] : null;

        private static MessageRules.Rule Pressed(Thing thing, Interactable part, int state, Human actorHuman)
        {
            if (part == null) return null;
            if (OpensGas(thing, part, state != 0) || TurnsUpTank(thing, part) || SwitchesOnHazard(thing, part, state) ||
                MessageRules.SwitchesOn(part.Action == InteractableType.OnOff && CarriedDevice(thing, actorHuman), part.State, state))
                return MessageRules.Hazard;
            return IsDoorPart(thing, part) ? MessageRules.DoorUse : null;
        }

        private static bool CarriedDevice(Thing thing, Human actorHuman) =>
            actorHuman != null && thing is DynamicThing item && !(thing is Entity) && item.RootParentHuman == actorHuman && !IsGear(thing);

        internal static bool IsGear(Thing thing) =>
            thing is Tool || thing is Assets.Scripts.Objects.Clothing.Suit || thing is Assets.Scripts.Objects.Clothing.SuitBase ||
            thing is HelmetBase || thing is GasMask || thing is Jetpack;

        private static bool OpensGas(Thing thing, Interactable part, bool opens) =>
            MessageRules.OpensGas(IsGasContainer(thing), part.Action == InteractableType.Open, thing.IsOpen, opens);

        internal static bool IsGasContainer(Thing thing) => thing is GasCanister;

        private static bool TurnsUpTank(Thing thing, Interactable part) =>
            thing is DynamicGasCanister && part.Action == InteractableType.Button2;

        private static void ShowTrueState(object msg)
        {
            long id = msg is InteractionMessage m ? (m.InteractWith ? m.DestinationId : m.SourceId)
                : msg is RequestInteractionToServer r ? r.InteractThingId : 0;
            if (id != 0 && Thing.Find(id) is DynamicGasCanister tank) tank.NetworkUpdateFlags |= 256;
        }

        private static bool SwitchesOnHazard(Thing thing, Interactable part, int state) =>
            MessageRules.SwitchesOn(HazardSwitch(thing) == part.Action, part.State, state);

        internal static InteractableType? HazardSwitch(Thing thing)
        {
            if (thing is StackableLight || thing is Dynamite || thing is Assets.Scripts.Objects.Weapons.Grenade || thing is WeldingTorch ||
                thing is global::Objects.Items.PneumaticMiningDrill || thing is DynamicScrubber || thing is DynamicAirConditioner)
                return InteractableType.OnOff;
            if (thing is ItemExplosive || thing is FireExtinguisher || thing is LiquidVacuum) return InteractableType.Activate;
            return null;
        }

        internal static bool IsDoorPart(Thing thing, Interactable part) =>
            part?.Action == InteractableType.Open && thing is Assets.Scripts.Objects.Structures.Door &&
            !(thing is Assets.Scripts.Objects.Structures.Dock) && !(thing is Assets.Scripts.Objects.Structures.WindowShutter);

        private static bool IsHazard(DynamicThing item) => HazardSwitch(item) != null;

        private static bool IsSelfUse(DynamicThing item) =>
            item is Food || item is FoodContainer || item is HydrationBase || item is Egg || item is Plant || item is HealthPill ||
            item is StunPill || item is HandSanitizer || item is SanitationPacket || item is SanitationStack || item is DuctTape ||
            item is HemDroidRepairKit || item is global::Injector;

        private static bool ClickMovesItems(Thing target, Interactable part, Slot hand, ulong actor)
        {
            var slot = part.Slot;
            var inSlot = slot?.Get();
            bool onItem = target is DynamicThing && !(target is Human);
            return MessageRules.ClickMovesItems(slot != null, hand?.Get() == null, inSlot == null, GetsUp(part, actor), onItem);
        }

        private static bool GetsUp(Interactable part, ulong actor) =>
            part.Slot?.Get() is Human sitting && actor != 0 && Identity.SteamIdOf(sitting) == actor;

        private static bool BoardsAgain(Thing target, Interactable part, ulong actor) =>
            target is IPlayerVehicle && part.Slot?.Type == Slot.Class.Entity && Trespass.CameWith(target, actor);

        private static readonly Dictionary<ulong, float> LastNotice = new Dictionary<ulong, float>();
        private static readonly Dictionary<(ulong, string), float> LastKindNotice = new Dictionary<(ulong, string), float>();
        private const float NoticeEvery = 10f, SameNoticeEvery = 30f;

        private static void Denied(Client client, ulong actor, Human actorHuman, Claim claim, MessageInfo info)
        {
            string name = actorHuman != null ? Identity.NameOf(actorHuman) : Identity.NameOf(client);
            Tell(client, actor, name, claim, What(info.Rule), info.Name);
        }

        internal static void Refused(ulong actor, Claim claim, string what, string action)
        {
            var client = Notify.ClientOf(actor);
            var human = SenderContext.CharacterOf(actor);
            string name = human != null ? Identity.NameOf(human) : client != null ? Identity.NameOf(client) : World.NameOf(actor);
            Tell(client, actor, name, claim, what, action);
        }

        private static void Tell(Client client, ulong actor, string name, Claim claim, string what, string action)
        {
            float now = Time.unscaledTime;
            var kindKey = (actor, claim.Id + "|" + what);
            if (LastNotice.TryGetValue(actor, out float last) && now - last < NoticeEvery) return;
            if (LastKindNotice.TryGetValue(kindKey, out float lastKind) && now - lastKind < SameNoticeEvery) return;
            LastNotice[actor] = now;
            LastKindNotice[kindKey] = now;

            Plugin.Log.LogInfo($"Blocked {action} from {(client != null ? Identity.NameOf(client) : name)} ({actor}) at {claim.DisplayName}.");
            string text = Refusal(actor, claim, what);
            if (client != null) RemoteChat.SendPrivate(client, text);
            else if (Notify.IsHost(actor)) Identity.PrintLocal(text);
            if (what != "door") Incidents.Add(claim, L.T("incident." + what, ("player", name)));
        }

        private static string Refusal(ulong actor, Claim claim, string what)
        {
            var role = claim.RoleOf(actor);
            if (Pins.IsLocked(actor) && role != Role.None && (what == "door" || role != Role.Guest || !claim.IsServerOwned))
                return L.T("denied.pin", ("claim", claim.DisplayName));
            var human = SenderContext.CharacterOf(actor);
            bool inside = human != null && claim.Contains(human.Position.x, human.Position.z);
            if (what == "door")
                return L.T("denied.door", ("owner", claim.OwnerName)) +
                       (inside && RoomController.World?.GetRoom(human.Position) != null ? " " + L.T("door.locked_in") : "");
            if ((what == "build" || what == "drop" || what == "hazard") && human != null && !inside)
                return L.T("denied.zone", ("claim", claim.DisplayName), ("m", $"{ClaimGeometry.Zone:0}"));
            return L.Denied(what, claim);
        }

        private static readonly Dictionary<ulong, float> LastWarning = new Dictionary<ulong, float>();

        private static void WarnRarely(ulong actor, string text)
        {
            float now = Time.unscaledTime;
            if (LastWarning.TryGetValue(actor, out float last) && now - last < 10f) return;
            LastWarning[actor] = now;
            Plugin.Log.LogWarning(text);
        }

        private static void SelfOnlyDenied(Client client, ulong actor, MessageInfo info)
        {
            if (info.Rule.NewBodyCounts)
            {
                Plugin.Log.LogDebug($"Ignored {info.Name} from {Identity.NameOf(client)} ({actor}) about another character.");
                return;
            }
            WarnRarely(actor, $"Blocked {info.Name} from {Identity.NameOf(client)} ({actor}): it was about another player " +
                              "(only a manipulated client sends that).");
        }

        private static void LandingZoneDenied(Client client, ulong actor, MessageInfo info)
        {
            float now = Time.unscaledTime;
            if (LastNotice.TryGetValue(actor, out float last) && now - last < 3f) return;
            LastNotice[actor] = now;
            Plugin.Log.LogInfo($"Blocked {info.Name} from {Identity.NameOf(client)} ({actor}) at the landing zone.");
            RemoteChat.SendPrivate(client, L.T("landing.denied"));
        }

        private static string What(MessageRules.Rule rule)
        {
            if (rule.Denied != null) return rule.Denied;
            if (rule.ProtectPeople) return "attack";
            if (rule.ActorZone) return "drop";
            var p = rule.Needs;
            if ((p & Permission.Build) != 0) return "build";
            if ((p & Permission.Containers) != 0) return "take";
            if ((p & Permission.Mining) != 0) return "dig";
            if ((p & (Permission.Use | Permission.Doors)) != 0) return "use";
            return "other";
        }

        private static readonly Dictionary<long, float> Kicking = new Dictionary<long, float>();

        private static void KickCheater(Client client, ulong actor, string message)
        {
            float now = Time.unscaledTime;
            long connection = client?.connectionId ?? SenderContext.CurrentConnection;
            if (Kicking.TryGetValue(connection, out float since) && now - since < 10f) return;
            Kicking[connection] = now;
            string name = Claim.CleanName(client?.name) ?? actor.ToString();
            string text = $"Verboten: {name} ({actor}) sent '{message}', which only a server sends – a manipulated client." +
                          (client != null ? " Disconnected." : "");
            Plugin.Log.LogWarning(text);
            Identity.PrintLocal(text);
            foreach (var other in NetworkBase.Clients)
                if (other != null && !other.IsHost && Identity.IsProvenAdmin(other.ClientId))
                    RemoteChat.SendPrivate(other, text);
            if (client == null) return;
            SenderContext.RemoveFromServer(client, L.T("cheat.kicked"));
        }

        public static void Reset()
        {
            LastSenders.Clear();
            LastWarning.Clear();
            LastNotice.Clear();
            LastKindNotice.Clear();
            Kicking.Clear();
        }

        private sealed class MessageInfo
        {
            private static readonly Dictionary<Type, MessageInfo> Cache = new Dictionary<Type, MessageInfo>();

            public string Name;
            public MessageRules.Rule Rule;
            private readonly List<Func<object, long>> _ids = new List<Func<object, long>>();
            private readonly List<Func<object, Vector3>> _positions = new List<Func<object, Vector3>>();
            private readonly List<Func<object, Grid3>> _cells = new List<Func<object, Grid3>>();
            private readonly List<Action<object, ulong>> _creators = new List<Action<object, ulong>>();
            private Func<object, bool> _authoring;
            private Func<object, Vector3> _shotOrigin, _shotVelocity;
            private readonly List<Func<object, long>> _selfThings = new List<Func<object, long>>();
            private readonly List<Func<object, ulong>> _selfSteamIds = new List<Func<object, ulong>>();

            public static MessageInfo For(Type type)
            {
                if (Cache.TryGetValue(type, out var info)) return info;
                info = new MessageInfo { Name = type.Name, Rule = MessageRules.For(type.Name) };
                if (info.Rule.Check != MessageRules.Check.Skip) info.Inspect(type);
                if (info.Rule.SelfOnly) info.InspectSelf(type);
                Cache[type] = info;
                return info;
            }

            private Dictionary<MessageRules.Rule, MessageInfo> _with;

            public MessageInfo With(MessageRules.Rule rule)
            {
                if (_with == null) _with = new Dictionary<MessageRules.Rule, MessageInfo>();
                if (_with.TryGetValue(rule, out var info)) return info;
                info = (MessageInfo)MemberwiseClone();
                info.Rule = rule;
                info._with = _with;
                return _with[rule] = info;
            }

            private void InspectSelf(Type type)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (var f in type.GetFields(flags))
                {
                    if (f.FieldType == typeof(long)) _selfThings.Add(o => (long)f.GetValue(o));
                    else if (f.FieldType == typeof(ulong)) _selfSteamIds.Add(o => (ulong)f.GetValue(o));
                }
                foreach (var p in type.GetProperties(flags))
                {
                    if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                    if (p.PropertyType == typeof(long)) _selfThings.Add(o => (long)p.GetValue(o, null));
                    else if (p.PropertyType == typeof(ulong)) _selfSteamIds.Add(o => (ulong)p.GetValue(o, null));
                }
            }

            public bool IsAboutSelf(object msg, ulong sender)
            {
                foreach (var get in _selfSteamIds)
                {
                    ulong id = get(msg);
                    if (id != 0 && id != sender) return false;
                }
                foreach (var get in _selfThings)
                {
                    long id = get(msg);
                    if (id == 0) continue;
                    if (!(Thing.Find(id) is Human h)) return false;
                    ulong owner = Identity.SteamIdOf(h);
                    if (owner == sender) continue;
                    if (owner == 0 && Rule.NewBodyCounts) continue;
                    return false;
                }
                return true;
            }

            private void Inspect(Type type)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
                foreach (var f in type.GetFields(flags)) Add(f.Name, f.FieldType, o => f.GetValue(o), (o, v) => f.SetValue(o, v));
                foreach (var p in type.GetProperties(flags))
                {
                    if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                    Add(p.Name, p.PropertyType, o => p.GetValue(o, null), p.CanWrite ? (o, v) => p.SetValue(o, v, null) : (Action<object, object>)null);
                }
            }

            private void Add(string name, Type type, Func<object, object> get, Action<object, object> set)
            {
                if (type == typeof(long)) _ids.Add(o => (long)get(o));
                else if (type == typeof(Vector3) && name.IndexOf("Position", StringComparison.OrdinalIgnoreCase) >= 0)
                    _positions.Add(o => (Vector3)get(o));
                else if (type == typeof(Vector3) && Rule.Flight && name == "Origin") _shotOrigin = o => (Vector3)get(o);
                else if (type == typeof(Vector3) && Rule.Flight && name == "Velocity") _shotVelocity = o => (Vector3)get(o);
                else if (type == typeof(Grid3)) _cells.Add(o => (Grid3)get(o));
                else if (type == typeof(ulong) && set != null && (name == "CreatorSteamId" || name == "OwnerClientId"))
                    _creators.Add((o, v) => set(o, v));
                else if (type == typeof(bool) && name == "AuthoringMode") _authoring = o => (bool)get(o);
            }

            public bool ReferencesFlare(object msg)
            {
                foreach (var get in _ids)
                    if (Flares.IsFlare(get(msg))) return true;
                return false;
            }

            public bool ReferencesMarker(object msg)
            {
                foreach (var get in _ids)
                    if (Markers.IsMarker(get(msg))) return true;
                return false;
            }

            public bool IsAuthoring(object msg) => _authoring != null && _authoring(msg);

            public bool IsImplausibleShot(object msg, Human shooter)
            {
                if (_shotOrigin == null || _shotVelocity == null) return false;
                Vector3 o = _shotOrigin(msg), v = _shotVelocity(msg);
                if (!Finite(o) || !Finite(v) || v.magnitude > MessageRules.MaxShotSpeed) return true;
                return shooter != null && (o - shooter.Position).magnitude > MessageRules.MaxShotOffset;
            }

            private static bool Finite(Vector3 v) =>
                !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
                !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

            public void CorrectCreator(object msg, ulong actor)
            {
                foreach (var set in _creators) set(msg, actor);
            }

            public long FirstId(object msg)
            {
                foreach (var get in _ids)
                {
                    long id = get(msg);
                    if (id != 0) return id;
                }
                return 0;
            }

            public Claim FindBlocking(object msg, ClaimIndex index, ulong actor, Human actorHuman)
            {
                var needs = Rule.Needs;

                if (Rule.ActorZone && actorHuman != null)
                {
                    var a = actorHuman.Position;
                    var c = InOwnClaim(index, a, actor, needs) ? null : index.FirstBlockingNear(a.x, a.z, ClaimGeometry.Zone, actor, needs);
                    if (c != null)
                    {
                        if (!Rule.OwnBodyFree || !OnlyOwnBody(msg, actorHuman)) return c;
                    }
                }

                if (Rule.Flight)
                {
                    if (_shotOrigin == null || _shotVelocity == null) return index.Count > 0 ? index.Active[0] : null;
                    Vector3 from = _shotOrigin(msg), v = _shotVelocity(msg);
                    var to = from + new Vector3(v.x, 0f, v.z) * MessageRules.FlightSeconds;
                    float b = Rule.PositionBuffer;
                    var c = index.FirstBlockingNear(from.x, from.z, b, actor, needs) ?? index.FirstBlockingNear(to.x, to.z, b, actor, needs)
                            ?? AlongLine(from, to, index, actor, needs, b);
                    if (c != null) return c;
                }

                foreach (var get in _ids)
                {
                    long id = get(msg);
                    if (id == 0) continue;
                    var c = CheckReferencable(id, index, actor, actorHuman, needs);
                    if (c != null) return c;
                }
                if (Rule.IgnorePositions) return null;

                var points = new List<Vector3>(2);
                foreach (var get in _positions) points.Add(get(msg));
                if (_cells.Count > 0)
                {
                    var grid = GridController.World;
                    if (grid == null) return index.Count > 0 ? index.Active[0] : null;
                    foreach (var get in _cells) points.Add(grid.LocalToWorld(get(msg)));
                }
                float buffer = Rule.PositionBuffer;
                if (Rule.ProtectPeople && TargetsOwnStructure(msg, actor)) buffer = Rule.Buffer;
                foreach (var p in points)
                {
                    var c = InOwnClaim(index, p, actor, needs) ? null : index.FirstBlockingNear(p.x, p.z, buffer, actor, needs);
                    if (c != null) return c;
                }
                if (points.Count >= 2) return AlongLine(points[0], points[1], index, actor, needs, buffer);
                return null;
            }

            private bool TargetsOwnStructure(object msg, ulong actor)
            {
                foreach (var get in _ids)
                {
                    long id = get(msg);
                    if (id != 0 && Thing.Find(id) is Structure s && s.OwnerClientId == actor) return true;
                }
                return false;
            }

            private bool OnlyOwnBody(object msg, Human actorHuman)
            {
                ulong sender = Identity.SteamIdOf(actorHuman);
                if (!Identity.IsValidSteamId(sender)) return false;
                bool any = false;
                foreach (var get in _ids)
                {
                    long id = get(msg);
                    if (id == 0) continue;
                    if (!(Thing.Find(id) is Human h) || h.State != EntityState.Alive || Identity.SteamIdOf(h) != sender) return false;
                    any = true;
                }
                return any;
            }

            public bool TouchesLandingZone(object msg, List<LandingZone> zones)
            {
                if (zones.Count == 0 || Rule.Needs != Permission.Build || Rule.ProtectPeople) return false;
                foreach (var get in _ids)
                {
                    long id = get(msg);
                    if (id == 0) continue;
                    var thing = Thing.Find(id);
                    if (thing == null || thing is Entity) continue;
                    var carrier = thing.RootParentHuman;
                    if (carrier != null && !Identity.IsBody(carrier)) continue;
                    if (InLandingZone(thing.Position, zones)) return true;
                }
                if (Rule.IgnorePositions) return false;
                foreach (var get in _positions)
                    if (InLandingZone(get(msg), zones)) return true;
                if (_cells.Count > 0)
                {
                    var grid = GridController.World;
                    if (grid == null) return true;
                    foreach (var get in _cells)
                        if (InLandingZone(grid.LocalToWorld(get(msg)), zones)) return true;
                }
                return false;
            }

            private static bool InLandingZone(Vector3 p, List<LandingZone> zones)
            {
                foreach (var z in zones)
                {
                    float dx = p.x - z.X, dz = p.z - z.Z, r = z.ProtectedRadius;
                    if (dx * dx + dz * dz < r * r) return true;
                }
                return false;
            }

            private static bool InOwnClaim(ClaimIndex index, Vector3 p, ulong actor, Permission needs)
            {
                var c = index.At(p.x, p.z);
                return c != null && (c.PermissionsOf(actor) & needs) == needs;
            }

            private Claim CheckReferencable(long id, ClaimIndex index, ulong actor, Human actorHuman, Permission needs)
            {
                var thing = Thing.Find(id);
                if (thing != null) return CheckThing(thing, index, actor, actorHuman, needs);

                if (!Referencable.Referencables.TryGetValue(id, out var referencable) || referencable == null) return null;
                if (referencable is Atmosphere atmosphere)
                {
                    var p = atmosphere.WorldPosition;
                    return index.FirstBlockingNear(p.x, p.z, 0f, actor, needs);
                }
                if (referencable is StructureNetwork network) return CheckMembers(network.StructureList, index, actor, needs);
                if (referencable is CableNetwork cables) return CheckMembers(cables.CableList, index, actor, needs);
                return null;
            }

            private Claim CheckMembers<T>(IEnumerable<T> members, ClaimIndex index, ulong actor, Permission needs)
            {
                int n = 0;
                foreach (var m in members)
                {
                    if (++n > MaxNetworkMembers) break;
                    Thing t = m as Thing ?? (m as INetworkedStructure)?.GetAsThing;
                    if (t == null) continue;
                    var p = t.Position;
                    var c = index.FirstBlockingNear(p.x, p.z, 0f, actor, needs);
                    if (c != null) return c;
                }
                return null;
            }

            private Claim CheckThing(Thing thing, ClaimIndex index, ulong actor, Human actorHuman, Permission needs)
            {
                var person = thing as Human ?? thing.RootParentHuman;
                if (person != null && (person == thing || !Identity.IsBody(person))) return CheckPerson(person, index, actor, actorHuman, needs);
                var p = thing.Position;
                return index.FirstBlockingNear(p.x, p.z, 0f, actor, needs);
            }

            private Claim CheckPerson(Human person, ClaimIndex index, ulong actor, Human actorHuman, Permission needs)
            {
                if (needs == Permission.None || person == actorHuman) return null;
                ulong id = Identity.SteamIdOf(person);
                if (id == actor || (!Rule.ProtectPeople && Plugin.Store.Friends.Are(id, actor))) return null;
                var p = person.Position;
                return index.FirstBlockingNear(p.x, p.z, 0f, actor, Rule.ProtectPeople ? Permission.Entry : Permission.Containers);
            }

            private static Claim AlongLine(Vector3 a, Vector3 b, ClaimIndex index, ulong actor, Permission needs, float buffer)
            {
                float length = Vector3.Distance(a, b);
                int steps = Mathf.Clamp(Mathf.CeilToInt(length), 1, 500);
                for (int i = 1; i < steps; i++)
                {
                    var p = Vector3.Lerp(a, b, i / (float)steps);
                    var c = index.FirstBlockingNear(p.x, p.z, buffer, actor, needs);
                    if (c != null) return c;
                }
                return null;
            }
        }
    }
}
