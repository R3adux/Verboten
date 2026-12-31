using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class World
    {
        public static long Minute;

        public static bool IsCreative
        {
            get
            {
                try { return WorldManager.Instance != null && WorldManager.Instance.GameMode == GameMode.Creative; }
                catch { return false; }
            }
        }

        public static bool IsJoinPause => NetworkBase.IsPaused && WorldManager.IsGamePaused;

        public static List<LandingZone> LandingZones()
        {
            var list = new List<LandingZone>();
            var data = WorldSetting.Current?.StartLocationData;
            if (data is RoundRobinStartLocationData rr && rr.Locations != null)
            {
                foreach (var loc in rr.Locations) Add(loc, list);
            }
            else
            {
                Add(data, list);
            }
            return list;
        }

        private static void Add(StartLocationData loc, List<LandingZone> list)
        {
            if (loc?.Position == null) return;
            var p = loc.WorldPosition();
            list.Add(new LandingZone { X = p.x, Z = p.z, SpawnRadius = loc.GetSpawnRadius() });
        }

        public static bool IsActivePlayer(ulong steamId)
        {
            if (!Identity.IsValidSteamId(steamId)) return false;
            if (Online.Contains(steamId)) return true;
            if (Plugin.Store.Index.OwnedBy(steamId).Count > 0) return true;
            long? away = Plugin.Players.MinutesAway(steamId, Minute);
            return away.HasValue && away.Value <= Math.Max(1, Plugin.Settings.ClaimExpiryDays.Value) * 1440L;
        }

        private static Structure[] _snapshot;

        private static Structure[] AllStructures() => _snapshot ?? UnityEngine.Object.FindObjectsOfType<Structure>();

        public static void WithSnapshot(Action action)
        {
            var before = _snapshot;
            _snapshot = AllStructures();
            try { action(); }
            finally { _snapshot = before; }
        }

        public static List<Structure> ForeignActiveStructures(float minX, float maxX, float minZ, float maxZ, Func<ulong, bool> isOurs)
        {
            var result = new List<Structure>();
            foreach (var s in AllStructures())
            {
                ulong owner = s.OwnerClientId;
                if (!Identity.IsValidSteamId(owner) || isOurs(owner)) continue;
                var p = s.Position;
                if (p.x < minX || p.x > maxX || p.z < minZ || p.z > maxZ) continue;
                if (IsActivePlayer(owner)) result.Add(s);
            }
            return result;
        }

        public static bool IsBuilder(ulong id) => Identity.IsValidSteamId(id) || id == Claim.ServerOwner;

        public static List<(Vector3 Position, ulong Owner)> StructuresIn(float minX, float maxX, float minZ, float maxZ)
        {
            var result = new List<(Vector3, ulong)>();
            foreach (var s in AllStructures())
            {
                ulong owner = s.OwnerClientId;
                if (!IsBuilder(owner)) continue;
                var p = s.Position;
                if (p.x < minX || p.x > maxX || p.z < minZ || p.z > maxZ) continue;
                result.Add((p, owner));
            }
            return result;
        }

        public static SiteMap.Mark[,] SiteMapAround(ulong me, Vector3 at)
        {
            SiteMap.Area(at.x, at.z, out float minX, out float maxX, out float minZ, out float maxZ);
            var buildings = new List<(float X, float Z, ulong Owner)>();
            foreach (var s in StructuresIn(minX, maxX, minZ, maxZ)) buildings.Add((s.Position.x, s.Position.z, s.Owner));
            var players = new List<(float X, float Z, ulong Id)>();
            foreach (var h in Human.AllHumans)
            {
                if (h == null || h.OrganBrain == null) continue;
                ulong id = Identity.SteamIdOf(h);
                if (!Identity.IsValidSteamId(id) || !Online.Contains(id)) continue;
                var p = h.Position;
                players.Add((p.x, p.z, id));
            }
            return SiteMap.Build(me, at.x, at.z, Plugin.Store.Index.Active, Plugin.Store.Friends, buildings, players);
        }

        public static int GiveStructures(Claim claim, ulong from, ulong to)
        {
            if (claim == null || !IsBuilder(from) || !IsBuilder(to) || from == to) return 0;
            int moved = 0;
            foreach (var s in UnityEngine.Object.FindObjectsOfType<Structure>())
            {
                if (s.OwnerClientId != from) continue;
                var p = s.Position;
                if (!claim.Contains(p.x, p.z)) continue;
                s.OwnerClientId = to;
                moved++;
            }
            return moved;
        }

        public static string NameOf(ulong steamId)
        {
            if (steamId == Claim.ServerOwner) return L.T("server.owner");
            var human = SenderContext.CharacterOf(steamId);
            if (human != null) return Identity.NameOf(human);
            var known = Plugin.Players.Get(steamId);
            return !string.IsNullOrEmpty(known?.Name) ? known.Name : steamId.ToString();
        }

        public static List<Structure> AnchorsIn(Claim claim, long exceptId)
        {
            var result = new List<Structure>();
            foreach (var s in UnityEngine.Object.FindObjectsOfType<Autolathe>())
            {
                if (s == null || s.ReferenceId == exceptId || s.BeingDestroyed) continue;
                var p = s.Position;
                if (claim.Contains(p.x, p.z)) result.Add(s);
            }
            return result;
        }

        public static Vector3 ExitPoint(Claim claim, Vector3 from)
        {
            var index = Plugin.Store.Index;
            var candidates = new List<Vector3>
            {
                new Vector3(claim.MaxX + 2f, from.y, from.z),
                new Vector3(claim.MinX - 2f, from.y, from.z),
                new Vector3(from.x, from.y, claim.MaxZ + 2f),
                new Vector3(from.x, from.y, claim.MinZ - 2f),
            };
            candidates.Sort((a, b) => Flat(a, from).CompareTo(Flat(b, from)));
            foreach (var c in candidates)
            {
                var safe = SpawnPoint.GetSafePoint(c, Vector3.zero, avoidStructure: true);
                if (index.At(safe.x, safe.z) == null) return safe;
            }
            var zones = LandingZones();
            var fallback = zones.Count > 0 ? new Vector3(zones[0].X, from.y, zones[0].Z) : candidates[0];
            return SpawnPoint.GetSafePoint(fallback, Vector3.zero, avoidStructure: true);
        }

        public static Vector3 NextTo(Vector3 spot, Claim claim, ulong id)
        {
            var away = new Vector3(spot.x - (claim.MinX + claim.MaxX) / 2f, 0f, spot.z - (claim.MinZ + claim.MaxZ) / 2f).normalized * 3f;
            foreach (var way in new[] { away, new Vector3(-away.z, 0f, away.x), new Vector3(away.z, 0f, -away.x) })
            {
                var safe = SpawnPoint.GetSafePoint(spot + way, Vector3.zero, avoidStructure: true);
                if (Plugin.Store.Index.FirstBlockingNear(safe.x, safe.z, 0f, id, Permission.Containers) == null) return safe;
            }
            return spot;
        }

        private static float Flat(Vector3 a, Vector3 b) => (a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z);

        public static List<DynamicThing> Dragged(Human human)
        {
            var dragged = new List<DynamicThing>();
            foreach (var hand in new[] { human.LeftHandSlot, human.RightHandSlot })
                if (hand?.Get() is DynamicThing thing && thing.IsBeingDragged) dragged.Add(thing);
            return dragged;
        }

        private static void LetGo(Rigidbody person)
        {
            foreach (var pivot in UnityEngine.Object.FindObjectsOfType<HingeJoint>())
                if (pivot.connectedBody == person) UnityEngine.Object.Destroy(pivot.gameObject);
        }

        public static void Teleport(DynamicThing thing, Vector3 position)
        {
            if (thing == null) return;
            var limp = thing is Entity entity && entity.IsRagdoll ? entity : null;
            if (limp != null) limp.SetRagdoll(false);
            if (thing is Human) LetGo(thing.RigidBody);
            thing.ThingTransformPosition = position;
            thing.Position = position;
            var body = thing.RigidBody;
            if (body != null)
            {
                body.position = position;
                if (!body.isKinematic)
                {
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            thing.ResetInterpolation();
            if (limp != null) limp.SetRagdoll(true);
        }
    }
}
