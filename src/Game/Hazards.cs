using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using HarmonyLib;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Hazards
    {
        private static volatile HashSet<long> _barred = new HashSet<long>();

        public static void Register()
        {
            Hooks.Add(Hooks.Kind.Protection, "Frozen gas does not melt in the hands of those who may not drop anything there",
                "Ice.CanMelt", () => AccessTools.PropertyGetter(typeof(Ice), nameof(Ice.CanMelt)),
                typeof(Hazards), postfix: nameof(CanMeltPostfix));
            Hooks.Add(Hooks.Kind.Protection, "A jetpack lets no propellant out where its wearer may not drop anything",
                "Jetpack.OnAtmosphericTick", () => AccessTools.Method(typeof(Jetpack), nameof(Jetpack.OnAtmosphericTick)),
                typeof(Hazards), prefix: nameof(JetpackTickPrefix));
        }

        private static bool JetpackTickPrefix(Jetpack __instance)
        {
            try
            {
                if (__instance is JetpackElectric) return true;
                var wearer = __instance.RootParentHuman;
                return wearer == null || !_barred.Contains(wearer.ReferenceId);
            }
            catch
            {
                return true;
            }
        }

        private static void CanMeltPostfix(Ice __instance, ref bool __result)
        {
            if (!__result) return;
            try
            {
                var carrier = __instance.RootParentHuman;
                if (carrier != null && _barred.Contains(carrier.ReferenceId)) __result = false;
            }
            catch
            {
            }
        }

        public static void Watch()
        {
            var index = Plugin.Store.Index;
            if (index.Count == 0)
            {
                if (_barred.Count > 0) _barred = new HashSet<long>();
                return;
            }
            var barred = new HashSet<long>();
            foreach (var human in Human.AllHumans)
            {
                if (human == null || human.BeingDestroyed || human.State == EntityState.Dead || human.State == EntityState.Decay) continue;
                ulong id = Identity.SteamIdOf(human);
                if (!Identity.IsValidSteamId(id) || IsFree(id)) continue;
                ulong rights = Pins.IsLocked(id) ? 0 : id;
                var p = human.Position;
                var here = index.At(p.x, p.z);
                if (here != null && (here.PermissionsOf(rights) & Permission.Containers) != 0) continue;
                var claim = index.FirstBlockingNear(p.x, p.z, ClaimGeometry.Zone, rights, Permission.Containers);
                if (claim == null) continue;
                barred.Add(human.ReferenceId);
                CloseCanisters(human, id, claim, 0);
            }
            _barred = barred;
        }

        public static void Reset() => _barred = new HashSet<long>();

        private static bool IsFree(ulong id) => Notify.IsHost(id) || (Identity.IsAdminId(id) && SenderContext.IsVerifiedPlayer(id));

        private static void CloseCanisters(Thing holder, ulong id, Claim claim, int depth)
        {
            if (holder?.Slots == null || depth > 3) return;
            foreach (var slot in holder.Slots)
            {
                var item = slot?.Get();
                if (item == null) continue;
                var hazard = Protection.HazardSwitch(item);
                var on = hazard == InteractableType.OnOff ? item.InteractOnOff
                    : hazard == InteractableType.Activate ? item.InteractActivate
                    : !Protection.IsGear(item) && !(item is Entity) ? item.InteractOnOff : null;
                if (Protection.IsGasContainer(item) && item.IsOpen && item.InteractOpen != null)
                {
                    OnServer.Interact(item.InteractOpen, 0);
                    Protection.Refused(id, claim, "hazard", $"open {Claim.CleanName(item.DisplayName) ?? "gas canister"} (closed it)");
                }
                else if (item is Jetpack jetpack && !(jetpack is JetpackElectric) && jetpack.InteractActivate != null &&
                         jetpack.InteractActivate.State != 0)
                {
                    OnServer.Interact(jetpack.InteractActivate, 0);
                    Protection.Refused(id, claim, "hazard", "jetpack (switched it off)");
                }
                else if (item is DynamicGasCanister tank && tank.OutputSetting > 0f)
                {
                    tank.OutputSetting = 0f;
                    Protection.Refused(id, claim, "hazard", $"{Claim.CleanName(item.DisplayName) ?? "portable tank"} letting gas out (turned it down)");
                }
                else if (on != null && on.State != 0)
                {
                    OnServer.Interact(on, 0);
                    Protection.Refused(id, claim, "hazard", $"{Claim.CleanName(item.DisplayName) ?? item.GetType().Name} on (switched it off)");
                }
                CloseCanisters(item, id, claim, depth + 1);
            }
        }
    }
}
