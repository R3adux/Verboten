using System;
using Assets.Scripts;
using Assets.Scripts.Objects;
using HarmonyLib;
using Objects.Electrical;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Pylons
    {
        public static void Register()
        {
            Hooks.Add(Hooks.Kind.Protection, "No microwave pylon links into claims", "MicrowavePylon.InteractWith",
                () => AccessTools.Method(typeof(MicrowavePylon), nameof(MicrowavePylon.InteractWith),
                    new[] { typeof(Interactable), typeof(Interaction), typeof(bool) }),
                typeof(Pylons), prefix: nameof(InteractWithPrefix));
        }

        private static bool InteractWithPrefix(MicrowavePylon __instance, Interactable __0, bool __2)
        {
            try
            {
                if (!__2 || !GameManager.RunSimulation || __0 == null || __0.Action != InteractableType.OnOff) return true;
                if (__instance.OnOff) return true;
                var target = __instance.Target;
                if (target == null) return true;
                var index = Plugin.Store.Index;
                if (index.Count == 0) return true;

                ulong actor = 0;
                switch (SenderContext.CurrentOrigin)
                {
                    case SenderContext.Origin.Local:
                        return true;
                    case SenderContext.Origin.Network:
                        if (SenderContext.TryGetSender(out var sender))
                        {
                            if (sender.Verified && Identity.IsAdminId(sender.SteamId)) return true;
                            actor = sender.SteamId;
                        }
                        break;
                }
                ulong rights = actor != 0 && !Pins.IsLocked(actor) ? actor : 0;
                var claim = Blocking(index, __instance, rights) ?? Blocking(index, target, rights);
                if (claim == null) return true;

                if (actor != 0) Protection.Refused(actor, claim, "link", "linking microwave pylons");
                else Plugin.Log.LogInfo($"Blocked linking microwave pylons at {claim.DisplayName}: sender unknown.");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Microwave pylon check failed (blocked): {ex}");
                return Plugin.Store.Index.Count == 0;
            }
        }

        private static Claim Blocking(ClaimIndex index, Thing pylon, ulong rights)
        {
            var p = pylon.Position;
            return index.FirstBlockingNear(p.x, p.z, 0f, rights, Permission.Build);
        }
    }
}
