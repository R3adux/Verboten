using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using Verboten.Core;

namespace Verboten.Game
{
    public static class FirstStart
    {
        private const int MaxNames = 3;
        private const float Attached = 4f;

        public static bool BuildersKnown;
        public static bool NoClaimsFile;

        private sealed class Report
        {
            public readonly List<string> ClaimIds = new List<string>();
            public readonly List<string> Refused = new List<string>();
            public readonly HashSet<string> Reasons = new HashSet<string>();
        }

        public static void Reset()
        {
            BuildersKnown = false;
            NoClaimsFile = false;
        }

        public static void Run()
        {
            if (BuildersKnown) return;
            bool claimAutolathes = NoClaimsFile;
            BuildersKnown = true;
            NoClaimsFile = false;
            try
            {
                World.WithSnapshot(() =>
                {
                    MarkBuildersSeen();
                    if (claimAutolathes) ClaimAutolathes();
                });
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Protecting the bases that already stand failed: {ex}");
            }
        }

        private static void MarkBuildersSeen()
        {
            var builders = new HashSet<ulong>();
            foreach (var s in World.StructuresIn(float.MinValue, float.MaxValue, float.MinValue, float.MaxValue))
                if (Identity.IsValidSteamId(s.Owner)) builders.Add(s.Owner);
            var dead = new Dictionary<ulong, string>();
            foreach (var bag in DynamicBodyBag.AllBodyBags)
            {
                var brain = bag != null ? bag.BrainSlot?.Get<Brain>() : null;
                if (brain != null) dead[brain.ClientId] = bag.PlayersDisplayName;
            }
            foreach (var id in builders)
            {
                if (Plugin.Players.Get(id) != null) continue;
                var human = SenderContext.CharacterOf(id);
                dead.TryGetValue(id, out string nameOfDead);
                Plugin.Players.Seen(id, human != null ? Identity.NameOf(human) : nameOfDead, World.Minute);
            }
        }

        private static void ClaimAutolathes()
        {
            var autolathes = new List<Autolathe>();
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Autolathe>())
                if (a != null && !a.BeingDestroyed && Identity.IsValidSteamId(a.OwnerClientId)) autolathes.Add(a);
            if (autolathes.Count == 0) return;
            autolathes.Sort((a, b) => a.ReferenceId.CompareTo(b.ReferenceId));

            var reports = new Dictionary<ulong, Report>();
            foreach (var a in autolathes)
            {
                ulong owner = a.OwnerClientId;
                var p = a.Position;
                if (!reports.TryGetValue(owner, out var report)) reports[owner] = report = new Report();
                if (Plugin.Store.Index.At(p.x, p.z) != null) continue;

                string name = World.NameOf(owner);
                var result = ClaimActions.Evaluate(owner, name, p, a.ReferenceId);
                string others = result.Success ? OthersAt(result.Claim) : null;
                if (result.Success && others == null) result = ClaimActions.CreateFromAnchor(owner, name, p, a.ReferenceId);
                if (result.Success && others == null)
                {
                    report.ClaimIds.Add(result.Claim.Id);
                    continue;
                }
                string reason = others != null
                    ? L.T("first.shared", ("player", others), ("anchor", L.Anchor))
                    : result.Message + (result.Hint != null ? " " + result.Hint : "");
                Plugin.Log.LogInfo($"No claim for the autolathe of {name} ({owner}) at ({p.x:0}, {p.z:0}): {reason}");
                if (report.Reasons.Add(reason))
                    report.Refused.Add(L.T("first.refused", ("anchor", L.Anchor), ("x", $"{p.x:0}"), ("z", $"{p.z:0}"), ("reason", reason)));
            }
            ClaimActions.RegrowAll();

            int count = 0;
            foreach (var kv in reports)
            {
                var claims = new List<Claim>();
                var remarks = new List<string>();
                foreach (var id in kv.Value.ClaimIds)
                {
                    var claim = Plugin.Store.Index.FindById(id);
                    if (claim == null) continue;
                    claims.Add(claim);
                    Plugin.Log.LogInfo($"{claim.DisplayName} ({claim.OwnerId}): {claim.Width:0} x {claim.Depth:0} m around the autolathe at ({claim.AnchorX:0}, {claim.AnchorZ:0}).");
                    ClaimActions.FitToBase(claim.Clone(), out string note);
                    if (note != null && !remarks.Contains(note)) remarks.Add(note);
                }
                count += claims.Count;
                remarks.AddRange(kv.Value.Refused);
                Plugin.Players.GetOrAdd(kv.Key).Notices.Add(Texts.FirstStart(claims, remarks));
            }
            Plugin.Log.LogInfo($"First start in this world: {count} claim(s) for {autolathes.Count} autolathe(s) of {reports.Count} player(s).");
        }

        private static string OthersAt(Claim c)
        {
            const float zone = ClaimGeometry.Zone, strip = zone + 2f, look = strip + Attached;
            var around = World.StructuresIn(c.MinX - look, c.MaxX + look, c.MinZ - look, c.MaxZ + look);
            var others = new List<ulong>();
            foreach (var s in around)
            {
                var p = s.Position;
                if (s.Owner == c.OwnerId || others.Contains(s.Owner) || !c.Near(p.x, p.z, strip) || !World.IsActivePlayer(s.Owner)) continue;
                if (c.Near(p.x, p.z, zone) || around.Exists(o => o.Owner == c.OwnerId &&
                        Math.Abs(o.Position.x - p.x) <= Attached && Math.Abs(o.Position.z - p.z) <= Attached))
                    others.Add(s.Owner);
            }
            foreach (var h in Human.AllHumans)
            {
                if (h == null || h.State == EntityState.Dead || h.State == EntityState.Decay) continue;
                ulong id = Identity.SteamIdOf(h);
                var p = h.Position;
                if (id == c.OwnerId || others.Contains(id) || !Identity.IsValidSteamId(id) || !c.Contains(p.x, p.z)) continue;
                if (h.ParentSlot?.Parent != null || RoomController.World.GetRoom(p) != null) others.Add(id);
            }
            if (others.Count == 0) return null;
            var names = new List<string>();
            foreach (var id in others)
                if (names.Count < MaxNames) names.Add(World.NameOf(id));
            return string.Join(", ", names);
        }
    }
}
