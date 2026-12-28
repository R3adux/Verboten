using System.Collections.Generic;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class BorderDisplay
    {
        private const float Range = 60f;

        private static readonly Dictionary<ulong, float> ShownUntil = new Dictionary<ulong, float>();

        public static List<Claim> GroupOf(Claim claim)
        {
            var mine = new List<Claim>();
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.OwnerId == claim.OwnerId && c.IsActive == claim.IsActive) mine.Add(c.Id == claim.Id ? claim : c);
            if (!mine.Exists(c => c.Id == claim.Id)) mine.Add(claim);
            foreach (var group in ClaimGeometry.TouchingGroups(mine))
                if (group.Exists(c => c.Id == claim.Id)) return group;
            return new List<Claim> { claim };
        }

        public static void ShowClaim(ulong steamId, Claim claim)
        {
            if (claim == null) return;
            Flares.AtCorners(GroupOf(claim), claim.RoleOf(steamId) != Role.None);
            Shown(steamId);
        }

        public static void ShowNear(ulong steamId)
        {
            var human = Notify.IsHost(steamId) ? Human.LocalHuman : SenderContext.CharacterOf(steamId);
            if (human == null) return;
            var here = human.Position;
            var near = new List<Claim>();
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.Near(here.x, here.z, Range)) near.Add(c);
            foreach (var group in ClaimGeometry.TouchingGroups(near)) Flares.AtCorners(group, group[0].RoleOf(steamId) != Role.None);
            bool any = near.Count > 0;
            var zones = World.LandingZones();
            for (int i = 0; i < zones.Count; i++)
            {
                float dx = here.x - zones[i].X, dz = here.z - zones[i].Z;
                if (Mathf.Abs(Mathf.Sqrt(dx * dx + dz * dz) - zones[i].ProtectedRadius) > Range) continue;
                Flares.AroundLandingZone(zones[i], i, here.y);
                any = true;
            }
            if (any) Shown(steamId);
        }

        public static bool IsShowing(ulong steamId) => ShownUntil.TryGetValue(steamId, out float until) && Time.unscaledTime < until;

        private static void Shown(ulong steamId) => ShownUntil[steamId] = Time.unscaledTime + Flares.Duration;

        public static void Reset() => ShownUntil.Clear();
    }
}
