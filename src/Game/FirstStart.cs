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
        public static bool BuildersKnown;
        public static bool SharedKnown;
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
            SharedKnown = false;
            NoClaimsFile = false;
        }

        public static void Run()
        {
            bool markBuilders = !BuildersKnown, claimShared = !SharedKnown, claimAll = NoClaimsFile;
            if (!markBuilders && !claimShared) return;
            BuildersKnown = true;
            SharedKnown = true;
            NoClaimsFile = false;
            try
            {
                World.WithSnapshot(() =>
                {
                    if (markBuilders) MarkBuildersSeen();
                    if (claimAll) ClaimAutolathes();
                    else if (claimShared) ClaimSharedBases();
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

        private static List<Autolathe> Autolathes()
        {
            var autolathes = new List<Autolathe>();
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Autolathe>())
                if (a != null && !a.BeingDestroyed && Identity.IsValidSteamId(a.OwnerClientId)) autolathes.Add(a);
            autolathes.Sort((a, b) => a.ReferenceId.CompareTo(b.ReferenceId));
            return autolathes;
        }

        private static void ClaimAutolathes()
        {
            var autolathes = Autolathes();
            if (autolathes.Count == 0) return;

            var reports = new Dictionary<ulong, Report>();
            foreach (bool lastTry in new[] { false, true })
                foreach (var a in autolathes)
                {
                    ulong owner = a.OwnerClientId;
                    var p = a.Position;
                    if (!reports.TryGetValue(owner, out var report)) reports[owner] = report = new Report();
                    if (Plugin.Store.Index.At(p.x, p.z) != null) continue;

                    string name = World.NameOf(owner);
                    var result = ClaimActions.CreateFromAnchor(owner, name, p, a.ReferenceId);
                    if (result.Success)
                    {
                        report.ClaimIds.Add(result.Claim.Id);
                        continue;
                    }
                    if (!lastTry) continue;
                    if (result.Ask != 0) Agreement.Wait(a, result.Ask);
                    string reason = result.Message + (result.Hint != null ? " " + result.Hint : "");
                    Plugin.Log.LogInfo($"No claim for the autolathe of {name} ({owner}) at ({p.x:0}, {p.z:0}): {reason}");
                    if (report.Reasons.Add(reason))
                        report.Refused.Add(L.T("first.refused", ("anchor", L.Anchor), ("x", $"{p.x:0}"), ("z", $"{p.z:0}"), ("reason", reason)));
                }
            LetResidentsStay();
            ClaimActions.RegrowAll();

            int count = 0;
            foreach (var kv in reports)
            {
                var claims = new List<Claim>();
                var remarks = new List<string>();
                void Remark(string text)
                {
                    if (text != null && !remarks.Contains(text)) remarks.Add(text);
                }
                foreach (var id in kv.Value.ClaimIds)
                {
                    var claim = Plugin.Store.Index.FindById(id);
                    if (claim == null) continue;
                    claims.Add(claim);
                    Plugin.Log.LogInfo($"{claim.DisplayName} ({claim.OwnerId}): {claim.Width:0} x {claim.Depth:0} m around the autolathe at ({claim.AnchorX:0}, {claim.AnchorZ:0})" +
                                       (claim.Builders.Count > 0 ? $", built together with {Texts.Names(claim.Builders)}." : "."));
                    Remark(Texts.SharedWith(claim));
                    ClaimActions.FitToBase(claim.Clone(), out string note);
                    Remark(note);
                }
                count += claims.Count;
                remarks.AddRange(kv.Value.Refused);
                Plugin.Players.GetOrAdd(kv.Key).Notices.Add(Texts.FirstStart(claims, remarks));
            }
            Plugin.Log.LogInfo($"First start in this world: {count} claim(s) for {autolathes.Count} autolathe(s) of {reports.Count} player(s).");
        }

        private static void LetResidentsStay()
        {
            foreach (var h in Human.AllHumans)
            {
                if (h == null || Identity.IsBody(h)) continue;
                ulong id = Identity.SteamIdOf(h);
                var p = h.Position;
                var home = Plugin.Store.Index.At(p.x, p.z);
                if (home == null || !Identity.IsValidSteamId(id) || home.IsOurs(id)) continue;
                if (h.ParentSlot?.Parent == null && RoomController.World.GetRoom(p) == null) continue;
                Plugin.Store.Update(home.Id, c => c.Builders.Add(id));
                Notify.Tell(id, ClaimActions.SharedNotice(home));
            }
        }

        private static void ClaimSharedBases()
        {
            foreach (var a in Autolathes())
            {
                ulong owner = a.OwnerClientId;
                var p = a.Position;
                if (Plugin.Store.Index.At(p.x, p.z) != null || Plugin.Store.Index.AbandonedAt(p.x, p.z) != null) continue;
                if (!World.IsActivePlayer(owner) || !ClaimActions.BuiltTogether(owner, p)) continue;
                string name = World.NameOf(owner);
                var result = ClaimActions.CreateFromAnchor(owner, name, p, a.ReferenceId);
                if (result.Success) Anchor.Announce(owner, name, result);
            }
        }
    }
}
