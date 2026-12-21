using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Util;
using HarmonyLib;
using Objects.Electrical;
using TerrainSystem;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Robots
    {
        private const float Interval = 1f;

        private static readonly Dictionary<long, ulong> Owners = new Dictionary<long, ulong>();
        private static readonly HashSet<long> Seen = new HashSet<long>();
        private static float _next;
        private static AccessTools.FieldRef<RobotMining, TargetMinableData?> _targetOf;

        public static void Register()
        {
            Hooks.Add(Hooks.Kind.Protection, "Robots of strangers cannot dig in claims", "Vein.TryMineServer",
                () =>
                {
                    _targetOf = AccessTools.FieldRefAccess<RobotMining, TargetMinableData?>("TargetMinable");
                    return AccessTools.Method(typeof(Vein), "TryMineServer", new[] { typeof(Vector3Int), typeof(Ore).MakeByRefType(), typeof(Vector3) });
                },
                typeof(Robots), prefix: nameof(TryMinePrefix));
            Hooks.Add(Hooks.Kind.Protection, "Horizontal quarries dig only where their builder may", "HorizontalQuarry.MineVoxelTerrain",
                () => AccessTools.Method(typeof(HorizontalQuarry), "MineVoxelTerrain", new[] { typeof(Vector3), typeof(float) }),
                typeof(Robots), prefix: nameof(QuarryPrefix));
        }

        public static void Load(IEnumerable<RobotOwner> owners)
        {
            Owners.Clear();
            Seen.Clear();
            if (owners == null) return;
            foreach (var o in owners)
            {
                if (o == null || o.RobotId == 0) continue;
                Owners[o.RobotId] = o.SteamId;
                Seen.Add(o.RobotId);
            }
        }

        public static List<RobotOwner> CopyForSave()
        {
            var list = new List<RobotOwner>(Owners.Count);
            foreach (var kv in Owners)
                if (Thing.Find(kv.Key) != null)
                    list.Add(new RobotOwner { RobotId = kv.Key, SteamId = kv.Value });
            return list;
        }

        public static void Reset()
        {
            Owners.Clear();
            Seen.Clear();
        }

        public static ulong OwnerOf(RobotMining robot) =>
            robot != null && Owners.TryGetValue(robot.ReferenceId, out ulong id) ? id : 0;

        public static void Tick()
        {
            if (!GameManager.RunSimulation || GameManager.GameState != GameState.Running) return;
            var robots = RobotMining.AllRobots;
            if (robots == null || robots.Count == 0) return;
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + Interval;

            var index = Plugin.Store.Index;
            foreach (var robot in new List<RobotMining>(robots))
            {
                if (robot == null || robot.BeingDestroyed) continue;
                long id = robot.ReferenceId;

                var carrier = robot.RootParentHuman;
                if (carrier != null)
                {
                    ulong by = Identity.SteamIdOf(carrier);
                    if (Identity.IsValidSteamId(by) && !Pins.IsLocked(by)) Owners[id] = by;
                    Seen.Add(id);
                    continue;
                }

                var p = robot.Position;
                var claim = index.At(p.x, p.z);
                if (!Seen.Contains(id))
                {
                    Seen.Add(id);
                    if (claim != null && !Owners.ContainsKey(id)) Owners[id] = claim.OwnerId;
                }
                if (claim == null || (claim.PermissionsOf(OwnerOf(robot)) & Permission.Mining) != 0) continue;

                World.Teleport(robot, World.ExitPoint(claim, p));
                Plugin.Log.LogInfo($"Moved a mining robot (#{id}, owner {OwnerOf(robot)}) out of {claim.DisplayName}.");
            }
        }

        private static bool TryMinePrefix(Vector3Int __0, ref Ore __1, ref bool __result)
        {
            try
            {
                if (SenderContext.CurrentOrigin != SenderContext.Origin.Local) return true;
                var index = Plugin.Store.Index;
                if (index.Count == 0) return true;
                var claim = index.At(__0.x, __0.z);
                if (claim == null) return true;
                var robots = RobotMining.AllRobots;
                if (robots == null || robots.Count == 0 || _targetOf == null) return true;

                foreach (var r in robots)
                {
                    if (r == null) continue;
                    var target = _targetOf(r);
                    if (!target.HasValue || target.Value.Vein == null) continue;
                    if (target.Value.Vein.GetMinableWorldPosition(target.Value.MinableIndex).FloorToInt() != __0) continue;
                    if ((claim.PermissionsOf(OwnerOf(r)) & Permission.Mining) != 0) continue;
                    __1 = null;
                    __result = false;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Robot mining check failed (allowed): {ex}");
                return true;
            }
        }

        private static bool QuarryPrefix(HorizontalQuarry __instance, Vector3 __0)
        {
            try
            {
                var index = Plugin.Store.Index;
                if (index.Count == 0 || __instance == null) return true;
                return index.FirstBlockingNear(__0.x, __0.z, MessageRules.MiningBuffer, __instance.OwnerClientId, Permission.Mining) == null;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Quarry check failed (not dug): {ex}");
                return false;
            }
        }
    }
}
