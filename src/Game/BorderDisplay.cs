using System.Collections.Generic;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class BorderDisplay
    {
        public const float Range = 60f;
        public const float Duration = 30f;

        private static readonly Dictionary<ulong, float> ShownUntil = new Dictionary<ulong, float>();

        public static int Start(Actor actor)
        {
            if (!actor.HasPosition) return 0;
            int shown = ShowNear(actor.SteamId, actor.Position, Duration);
            return shown;
        }

        public static void ShowOwnClaim(ulong steamId, Claim claim)
        {
            if (claim == null) return;
            Flares.AtCorners(GroupOf(claim), true, Duration);
            Shown(steamId, Duration);
        }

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

        public static int ShowNear(ulong steamId, float seconds)
        {
            var human = CharacterOf(steamId);
            return human != null ? ShowNear(steamId, human.Position, seconds) : 0;
        }

        public static void ShowNewClaim(ulong steamId, Claim claim)
        {
            if (claim == null) return;
            ShowOwnClaim(steamId, claim);
        }

        public static void ShowClaim(ulong steamId, Claim claim, float seconds)
        {
            if (claim == null) return;
            Flares.AtCorners(GroupOf(claim), claim.RoleOf(steamId) != Role.None, seconds);
            Shown(steamId, seconds);
        }

        public static bool IsShowing(ulong steamId) => ShownUntil.TryGetValue(steamId, out float until) && Time.unscaledTime < until;

        private static int ShowNear(ulong steamId, Vector3 here, float seconds)
        {
            int shown = 0;
            var near = new List<Claim>();
            foreach (var c in Plugin.Store.Index.Claims)
                if (c.Near(here.x, here.z, Range)) near.Add(c);
            foreach (var group in ClaimGeometry.TouchingGroups(near))
            {
                shown++;
                Flares.AtCorners(group, group[0].RoleOf(steamId) != Role.None, seconds);
            }
            var zones = World.LandingZones();
            for (int i = 0; i < zones.Count; i++)
            {
                var zone = zones[i];
                float r = zone.ProtectedRadius;
                float d = Mathf.Sqrt((here.x - zone.X) * (here.x - zone.X) + (here.z - zone.Z) * (here.z - zone.Z));
                if (Mathf.Abs(d - r) > Range) continue;
                shown++;
                Flares.AroundLandingZone(zone, i, here.y, seconds);
            }
            if (shown > 0) Shown(steamId, seconds);
            return shown;
        }

        private static void Shown(ulong steamId, float seconds)
        {
            if (Identity.IsValidSteamId(steamId)) ShownUntil[steamId] = Time.unscaledTime + seconds;
        }

        private static Human CharacterOf(ulong steamId) => Notify.IsHost(steamId) ? Human.LocalHuman : SenderContext.CharacterOf(steamId);

        public static void Reset() => ShownUntil.Clear();
    }
}
