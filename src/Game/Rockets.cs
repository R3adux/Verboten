using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects.Entities;
using HarmonyLib;
using Objects.Rockets;
using Objects.Rockets.Log;
using Objects.Rockets.Log.RocketEvents;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Rockets
    {
        private static readonly Dictionary<Rocket, SpaceMapNode> Returning = new Dictionary<Rocket, SpaceMapNode>();

        private static readonly object LogLock = new object();
        private static readonly Dictionary<long, int> LastLog = new Dictionary<long, int>();

        public static void Register()
        {
            var t = typeof(Rockets);
            Hooks.Add(Hooks.Kind.Protection, "No rocket destinations in foreign claims", "RocketAvionicsDevice.SetTargetDestination",
                () => AccessTools.Method(typeof(RocketAvionicsDevice), nameof(RocketAvionicsDevice.SetTargetDestination), new[] { typeof(SpaceMapNode) }),
                t, prefix: nameof(SetTargetDestinationPrefix));
            Hooks.Add(Hooks.Kind.Protection, "No rocket landings in foreign claims", "Rocket.EvaluateLaunchOrLandState",
                () => AccessTools.Method(typeof(Rocket), "EvaluateLaunchOrLandState", Type.EmptyTypes),
                t, prefix: nameof(EvaluatePrefix));
        }

        public static void Reset()
        {
            Returning.Clear();
            lock (LogLock) LastLog.Clear();
        }

        private static Claim Blocking(SpaceMapNode node, ulong owner)
        {
            if (node == null || !(node.Owner is LaunchMount mount)) return null;
            var index = Plugin.Store.Index;
            if (index.Count == 0) return null;
            var p = mount.Position;
            return index.FirstBlockingNear(p.x, p.z, 0f, World.IsBuilder(owner) ? owner : 0, Permission.Build);
        }

        private static bool SetTargetDestinationPrefix(RocketAvionicsDevice __instance, SpaceMapNode __0)
        {
            try
            {
                if (!GameManager.RunSimulation || __instance == null || __0 == null) return true;
                var claim = Blocking(__0, __instance.OwnerClientId);
                if (claim == null) return true;

                ulong sender = 0;
                if (!ThreadedManager.IsThread)
                {
                    if (SenderContext.CurrentOrigin == SenderContext.Origin.Local)
                        sender = GameManager.IsBatchMode ? 0 : Identity.SteamIdOf(Human.LocalHuman);
                    else if (SenderContext.CurrentOrigin == SenderContext.Origin.Network && SenderContext.TryGetSender(out var id))
                        sender = id.SteamId;
                }
                if (sender != 0) Protection.Refused(sender, claim, "land", "a rocket destination");
                else LogRarely(__instance.ReferenceId, $"Ignored a rocket destination at {claim.DisplayName} " +
                                                       $"(rocket of {__instance.OwnerClientId}, set by IC10 or an unknown sender).");
                return false;
            }
            catch (Exception ex)
            {
                LogRarely(-1, $"Rocket destination check failed (refused): {ex}");
                return Plugin.Store.Index.Count == 0;
            }
        }

        private static void LogRarely(long key, string text)
        {
            int now = Environment.TickCount;
            lock (LogLock)
            {
                if (LastLog.TryGetValue(key, out int last) && unchecked(now - last) < 60000) return;
                LastLog[key] = now;
            }
            Plugin.Log.LogInfo(text);
        }

        private static bool EvaluatePrefix(Rocket __instance)
        {
            try
            {
                if (!GameManager.RunSimulation || __instance == null) return true;
                if (IsLaunchMount(__instance.CurrentNode) && __instance.Progress > 0f && __instance.RocketState != RocketState.Launching)
                    return true;
                var transit = __instance.CurrentTransit;
                var destination = transit?.Destination;
                if (!IsLaunchMount(destination) || !(__instance.Progress > 0f) || __instance.RocketState == RocketState.Landing)
                    return true;
                if (Returning.TryGetValue(__instance, out var back) && back == destination)
                {
                    Returning.Remove(__instance);
                    return true;
                }

                var avionics = AvionicsOf(__instance);
                ulong owner = avionics != null ? avionics.OwnerClientId : 0;
                var claim = Blocking(destination, owner);
                if (claim == null) return true;

                var from = transit.From;
                __instance.ChangeTarget(from);
                RocketLog.Append(new RocketLandAbortedEvent(__instance)).Forget();
                if (IsLaunchMount(from)) Returning[__instance] = from;

                bool known = Identity.IsValidSteamId(owner);
                string name = known ? World.NameOf(owner) : "?";
                if (known && Notify.IsHere(owner)) Notify.Chat(owner, L.Denied("land", claim));
                Incidents.Add(claim, L.T("incident.land", ("player", name)));
                Plugin.Log.LogInfo($"A rocket of {name} ({owner}) aborted its landing at {claim.DisplayName}.");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Rocket landing check failed: {ex}");
                return true;
            }
        }

        private static bool IsLaunchMount(SpaceMapNode node) =>
            node != null && (node.NodeType == NodeType.LaunchPad || node.NodeType == NodeType.LowOrbitLaunchPad);

        private static RocketAvionicsDevice AvionicsOf(Rocket rocket)
        {
            var internals = rocket.RocketNetwork?.Internals;
            if (internals == null) return null;
            foreach (var part in internals)
                if (part is RocketAvionicsDevice avionics && avionics != null) return avionics;
            return null;
        }
    }
}
