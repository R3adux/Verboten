using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Rockets;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Payloads
    {
        private const float MountClearance = 100f;
        private const float MinWatch = 3f;
        private const float MaxWatch = 300f;
        private const float RestSpeed = 0.1f;

        private sealed class Watched
        {
            public DynamicThing Thing;
            public ulong Sender;
            public float Since;
            public float Until;
            public bool Told;
        }

        private static readonly List<Watched> Items = new List<Watched>();

        public static void Register()
        {
            var t = typeof(Payloads);
            Hooks.Add(Hooks.Kind.Protection, "Delivery containers land outside foreign claims", "DeliveryPayload.OnDeploy",
                () => AccessTools.Method(typeof(DeliveryPayload), nameof(DeliveryPayload.OnDeploy), Type.EmptyTypes),
                t, prefix: nameof(OnDeployPrefix), postfix: nameof(OnDeployPostfix));
            Hooks.Add(Hooks.Kind.Protection, "Orbital launch mounts keep clear of claims", "OrbitalLaunchMountPayload.IsClearOfStructures",
                () => AccessTools.Method(typeof(OrbitalLaunchMountPayload), "IsClearOfStructures", new[] { typeof(Vector3), typeof(Bounds) }),
                t, postfix: nameof(IsClearOfStructuresPostfix));
        }

        public static void Reset() => Items.Clear();

        public struct DeployState
        {
            public bool InBay;
            public ulong Builder;
        }

        private static void OnDeployPrefix(DeliveryPayload __instance, out DeployState __state)
        {
            __state = default;
            if (__instance != null && __instance.ParentSlot?.Parent is IPayloadMount mount)
                __state = new DeployState { InBay = true, Builder = (mount as Thing)?.OwnerClientId ?? 0 };
        }

        private static void OnDeployPostfix(DeliveryPayload __instance, DeployState __state)
        {
            try
            {
                if (!__state.InBay || __instance == null || __instance.ParentSlot != null || !GameManager.RunSimulation) return;
                if (Plugin.Store.Index.Count == 0) return;
                Items.RemoveAll(w => w.Thing == __instance);
                float now = Time.unscaledTime;
                var watched = new Watched { Thing = __instance, Sender = __state.Builder, Since = now, Until = now + MaxWatch };
                Items.Add(watched);
                Check(watched);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Delivery container check failed: {ex}");
            }
        }

        public static void Tick()
        {
            if (Items.Count == 0) return;
            float now = Time.unscaledTime;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                var w = Items[i];
                if (w.Thing == null || w.Thing.BeingDestroyed || w.Thing.ParentSlot != null || now > w.Until)
                {
                    Items.RemoveAt(i);
                    continue;
                }
                try
                {
                    if (Check(w)) w.Since = now;
                    else if (now - w.Since >= MinWatch && AtRest(w.Thing)) Items.RemoveAt(i);
                }
                catch (Exception ex)
                {
                    Items.RemoveAt(i);
                    Plugin.Log.LogError($"Delivery container check failed: {ex}");
                }
            }
        }

        private static bool Check(Watched w)
        {
            var index = Plugin.Store.Index;
            if (index.Count == 0) return false;
            ulong sender = w.Sender;
            bool known = Identity.IsValidSteamId(sender);
            ulong rights = sender == Claim.ServerOwner || (known && !Pins.IsLocked(sender)) ? sender : 0;
            var p = w.Thing.Position;
            var claim = index.FirstBlockingNear(p.x, p.z, 0f, rights, Permission.Containers);
            if (claim == null) return false;

            World.Teleport(w.Thing, World.ExitPoint(claim, p));
            if (w.Told) return true;
            w.Told = true;
            string name = known ? World.NameOf(sender) : "?";
            if (known && Notify.IsHere(sender)) Notify.Chat(sender, L.Denied("delivery", claim));
            Incidents.Add(claim, L.T("incident.drop", ("player", name)));
            Plugin.Log.LogInfo($"Set down a delivery container of {name} ({sender}) outside {claim.DisplayName}.");
            return true;
        }

        private static bool AtRest(DynamicThing thing)
        {
            var body = thing.RigidBody;
            return body == null || body.isKinematic || body.IsSleeping() || body.velocity.sqrMagnitude < RestSpeed * RestSpeed;
        }

        private static void IsClearOfStructuresPostfix(Vector3 __0, ref bool __result)
        {
            if (!__result) return;
            try
            {
                var index = Plugin.Store.Index;
                if (index.Count > 0 && index.FirstBlockingNear(__0.x, __0.z, MountClearance, 0, Permission.Build) != null)
                    __result = false;
            }
            catch (Exception ex)
            {
                __result = false;
                Plugin.Log.LogError($"Orbital launch mount check failed (place refused): {ex}");
            }
        }
    }
}
