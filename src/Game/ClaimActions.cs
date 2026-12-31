using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts.Objects;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class ClaimActions
    {
        public sealed class Result
        {
            public bool Success;
            public Claim Claim;
            public string Message;
            public string Hint;
            public bool TookOver;
            public string Note;
            public ulong Ask;

            public static Result Fail(string message, string hint = null) => new Result { Message = message, Hint = hint };
        }

        public static int MaxClaims => Math.Max(1, Plugin.Settings.ClaimsPerPlayer.Value);

        public static bool CanFound(ulong id) => Plugin.Store.Index.OwnedBy(id).Count < MaxClaims;

        public static Result Evaluate(ulong owner, string ownerName, Vector3 at, long anchorId, ulong agreed = 0)
        {
            var index = Plugin.Store.Index;
            var inside = index.At(at.x, at.z);
            if (inside != null) return Result.Fail(L.T("eval.inside", ("claim", inside.DisplayName)));
            if (!CanFound(owner)) return Result.Fail(L.T("eval.limit", ("max", MaxClaims)));

            var abandoned = index.AbandonedAt(at.x, at.z);
            if (abandoned != null)
                return new Result { Success = true, Claim = abandoned, Message = L.T("eval.abandoned", ("owner", abandoned.OwnerName)) };

            var candidate = Claim.Create(owner, ownerName, at.x, at.y, at.z, anchorId, ClaimGeometry.StartReach);
            candidate.Friends = Plugin.Store.Friends;
            var problem = ClaimGeometry.StartAround(candidate, index.Active, World.LandingZones());
            if (problem != null) return Result.Fail(L.Problem(problem) + ".", L.MoveHint(problem));

            var building = BuildingAt(at);
            var others = building.BuildersBesides(owner, World.IsActivePlayer);
            ulong most = others.Find(id => !candidate.IsOurs(id));
            int ours = 0;
            foreach (var id in building.Builders)
                if (candidate.IsOurs(id)) ours += building.PartsOf(id);
            if (most != 0 && most != agreed && SharedBase.IsSmall(ours, building.PartsOf(most)))
            {
                if (World.ForeignActiveStructures(candidate.MinX, candidate.MaxX, candidate.MinZ, candidate.MaxZ, candidate.IsOurs).Count > 0)
                    return new Result { Ask = most, Message = L.T("eval.foreign", ("player", World.NameOf(most)), ("anchor", L.Anchor)) };
                building = null;
                others.Clear();
            }
            candidate.Builders = others;
            FitToBase(candidate, out string note, building: building);
            return new Result { Success = true, Claim = candidate, Note = note, Message = L.T("eval.ok") };
        }

        private static SharedBase BuildingAt(Vector3 at)
        {
            var index = Plugin.Store.Index;
            float reach = ClaimGeometry.MaxReach;
            var parts = new List<(float X, float Z, ulong Owner)>();
            foreach (var s in World.StructuresIn(at.x - reach, at.x + reach, at.z - reach, at.z + reach))
                if (index.At(s.Position.x, s.Position.z) == null) parts.Add((s.Position.x, s.Position.z, s.Owner));
            return SharedBase.Around(at.x, at.z, parts);
        }

        public static bool BuiltTogether(ulong owner, Vector3 at)
        {
            foreach (var id in BuildingAt(at).Builders)
                if (id != owner && World.IsActivePlayer(id)) return true;
            return false;
        }

        public static string QuickProblem(ulong owner, Vector3 at)
        {
            var index = Plugin.Store.Index;
            if (index.At(at.x, at.z) != null || index.AbandonedAt(at.x, at.z) != null) return null;
            var candidate = Claim.Create(owner, "", at.x, at.y, at.z, 0, ClaimGeometry.StartReach);
            candidate.Friends = Plugin.Store.Friends;
            var problem = ClaimGeometry.StartAround(candidate, index.Active, World.LandingZones());
            if (problem == null) return null;
            string hint = L.MoveHint(problem);
            return L.Problem(problem) + "." + (hint != null ? " " + hint : "");
        }

        public static Result CreateFromAnchor(ulong owner, string ownerName, Vector3 at, long anchorId, ulong agreed = 0)
        {
            var eval = Evaluate(owner, ownerName, at, anchorId, agreed);
            if (!eval.Success) return eval;
            if (!eval.Claim.IsActive) return TakeOver(eval.Claim, owner, ownerName, anchorId, at);

            var claim = eval.Claim;
            Plugin.Store.Batch(list =>
            {
                CutBackAbandoned(list, claim);
                list.Add(claim);
                return true;
            });
            foreach (var id in claim.Builders)
                if (id != agreed && !Plugin.Store.Friends.Are(owner, id)) Notify.Tell(id, SharedNotice(claim));
            return new Result { Success = true, Claim = claim, Note = eval.Note, Message = L.T("eval.created", ("claim", claim.DisplayName)) };
        }

        public static string SharedNotice(Claim claim) => L.T("shared.notice", ("owner", claim.OwnerName), ("claim", claim.DisplayName));

        private static bool BelongsTo(Claim c, ulong builder, Vector3 p, SharedBase building = null)
        {
            var role = c.RoleOf(builder);
            return role == Role.Builder ? building?.Contains(p.x, p.z) ?? c.Contains(p.x, p.z) : role == Role.Owner || role == Role.Friend;
        }

        public static bool FitToBase(Claim c, out string note, bool ownOnly = false, SharedBase building = null)
        {
            note = null;
            var index = Plugin.Store.Index;
            float reach = ClaimGeometry.MaxReach, look = reach + ClaimGeometry.Zone;
            float minX = c.AnchorX, maxX = c.AnchorX, minZ = c.AnchorZ, maxZ = c.AnchorZ;
            var blocked = new List<(float X, float Z)>();
            var blockers = new List<(Vector3 Position, ulong Owner)>();
            var own = new List<Vector3>();
            foreach (var s in World.StructuresIn(c.AnchorX - look, c.AnchorX + look, c.AnchorZ - look, c.AnchorZ + look))
            {
                var p = s.Position;
                bool ours = BelongsTo(c, s.Owner, p, building);
                if (s.Owner == c.OwnerId && index.At(p.x, p.z) == null) own.Add(p);
                if (ours && (!ownOnly || s.Owner == c.OwnerId))
                {
                    if (Math.Abs(p.x - c.AnchorX) > reach || Math.Abs(p.z - c.AnchorZ) > reach) continue;
                    var home = index.At(p.x, p.z);
                    if (home != null && home.Id != c.Id) continue;
                    minX = Math.Min(minX, p.x); maxX = Math.Max(maxX, p.x);
                    minZ = Math.Min(minZ, p.z); maxZ = Math.Max(maxZ, p.z);
                }
                else if (!ours && building?.Contains(p.x, p.z) != true && !c.Contains(p.x, p.z) && World.IsActivePlayer(s.Owner))
                {
                    blocked.Add((p.x, p.z));
                    blockers.Add(s);
                }
            }
            bool changed = ClaimGeometry.GrowToCover(c, minX, maxX, minZ, maxZ, index.Active, World.LandingZones(), blocked);

            float m = ClaimGeometry.BaseMargin, near = m + ClaimGeometry.Zone;
            bool covered = c.MinX <= minX - m + 0.01f && c.MaxX >= maxX + m - 0.01f && c.MinZ <= minZ - m + 0.01f && c.MaxZ >= maxZ + m - 0.01f;
            var names = new List<string>();
            foreach (var b in covered ? new List<(Vector3 Position, ulong Owner)>() : blockers)
            {
                var p = b.Position;
                if (p.x < minX - near || p.x > maxX + near || p.z < minZ - near || p.z > maxZ + near) continue;
                string name = World.NameOf(b.Owner);
                if (!names.Contains(name) && names.Count < 3) names.Add(name);
            }
            note = names.Count > 0 ? L.T("fit.note", ("players", string.Join(", ", names))) : Uncovered(c, own);
            return changed;
        }

        private static string Uncovered(Claim c, List<Vector3> own)
        {
            int outside = 0;
            bool another = false, mayFound = Plugin.Store.Index.OwnedBy(c.OwnerId).FindAll(o => o.Id != c.Id).Count + 1 < MaxClaims;
            foreach (var p in own)
            {
                if (c.Contains(p.x, p.z)) continue;
                outside++;
                another = another || (mayFound && QuickProblem(c.OwnerId, p) == null);
            }
            if (outside == 0) return null;
            string text = L.T("fit.outside", ("count", outside));
            return another ? text + " " + L.T("fit.another", ("anchor", L.Anchor)) : text;
        }

        public static List<Claim> RefitBetween(ulong a, ulong b)
        {
            var grown = new List<string>();
            foreach (bool ownOnly in new[] { true, false })
            {
                var claims = new List<Claim>(Plugin.Store.Index.OwnedBy(a));
                claims.AddRange(Plugin.Store.Index.OwnedBy(b));
                foreach (var c in claims)
                    if (RefitBase(c.Id, ownOnly) && !grown.Contains(c.Id)) grown.Add(c.Id);
            }
            var result = new List<Claim>();
            foreach (var id in grown)
            {
                var c = Plugin.Store.Index.FindById(id);
                if (c != null) result.Add(c);
            }
            return result;
        }

        private static bool RefitBase(string claimId, bool ownOnly)
        {
            var live = Plugin.Store.Index.FindById(claimId);
            if (live == null || !live.IsActive) return false;
            var probe = live.Clone();
            if (!FitToBase(probe, out _, ownOnly)) return false;
            SetBounds(claimId, probe);
            return true;
        }

        public static void RegrowAll()
        {
            var before = new List<Claim>(Plugin.Store.Index.Active);
            if (before.Count == 0) return;
            var all = World.StructuresIn(float.MinValue, float.MaxValue, float.MinValue, float.MaxValue);
            foreach (bool ownOnly in new[] { true, false })
                foreach (var c in before) Regrow(c.Id, all, ownOnly);
            foreach (var c in before)
            {
                var now = Plugin.Store.Index.FindById(c.Id);
                if (now != null && (now.Width - c.Width > 0.1f || now.Depth - c.Depth > 0.1f))
                    Plugin.Log.LogInfo($"{now.DisplayName} covers more of its base now: {now.Width:0} x {now.Depth:0} m (was {c.Width:0} x {c.Depth:0} m).");
            }
        }

        private static void Regrow(string claimId, List<(Vector3 Position, ulong Owner)> all, bool ownOnly)
        {
            var index = Plugin.Store.Index;
            var live = index.FindById(claimId);
            if (live == null || !live.IsActive) return;
            float reach = ClaimGeometry.MaxReach, look = reach + ClaimGeometry.Zone;
            var standing = new List<(float X, float Z)>();
            var blocked = new List<(float X, float Z)>();
            foreach (var s in all)
            {
                var p = s.Position;
                float far = Math.Max(Math.Abs(p.x - live.AnchorX), Math.Abs(p.z - live.AnchorZ));
                if (far > look) continue;
                if (!BelongsTo(live, s.Owner, p))
                {
                    if (World.IsActivePlayer(s.Owner)) blocked.Add((p.x, p.z));
                    continue;
                }
                if (far > reach || (ownOnly && s.Owner != live.OwnerId)) continue;
                var home = index.At(p.x, p.z);
                if (home == null || home.Id == live.Id) standing.Add((p.x, p.z));
            }
            var probe = live.Clone();
            if (ClaimGeometry.GrowToEach(probe, standing, index.Active, World.LandingZones(), blocked)) SetBounds(claimId, probe);
        }

        private const float HintEvery = 300f;
        private static readonly Dictionary<ulong, float> LastHint = new Dictionary<ulong, float>();

        public static bool FollowBase(ulong builder, Vector3 p, bool hint = true, bool ownOnly = false)
        {
            var index = Plugin.Store.Index;
            var at = index.At(p.x, p.z);
            if (at != null)
            {
                if (!at.IsOurs(builder) || (ownOnly && at.OwnerId != builder)) return false;
                var fit = Follow(at, p, builder);
                if (hint && fit != Fit.Fits) Hint(builder, at, p, fit);
                return fit == Fit.Fits;
            }
            var own = Nearest(p, c => c.RoleOf(builder) == Role.Owner);
            var ownFit = own != null ? Follow(own, p, builder) : Fit.Full;
            if (ownFit == Fit.Fits) return true;
            var shared = ownOnly ? null : Nearest(p, c => c.RoleOf(builder) == Role.Friend || (c.RoleOf(builder) == Role.Builder && c.Near(p.x, p.z, ClaimGeometry.Gap)));
            if (shared != null && Follow(shared, p, builder) == Fit.Fits) return true;
            if (hint && own != null) Hint(builder, own, p, ownFit);
            return false;
        }

        private enum Fit { Fits, Full, Blocked }

        private static Claim Nearest(Vector3 p, Func<Claim, bool> fits)
        {
            Claim best = null;
            float bestDistance = float.MaxValue;
            foreach (var c in Plugin.Store.Index.Active)
            {
                if (!fits(c)) continue;
                float d = c.DistanceTo(p.x, p.z);
                if (d < bestDistance) { bestDistance = d; best = c; }
            }
            return best;
        }

        private static Fit Follow(Claim claim, Vector3 p, ulong builder)
        {
            var index = Plugin.Store.Index;
            bool inside = claim.Contains(p.x, p.z);
            float m = ClaimGeometry.BaseMargin;
            if (inside && p.x - m >= claim.MinX && p.x + m <= claim.MaxX && p.z - m >= claim.MinZ && p.z + m <= claim.MaxZ) return Fit.Fits;
            if (!inside && !ClaimGeometry.CouldReach(claim, p.x, p.z)) return Fit.Full;

            var zones = World.LandingZones();
            var probe = claim.Clone();
            bool grew = ClaimGeometry.GrowToCover(probe, p.x, p.x, p.z, p.z, index.Active, zones, null);
            if (grew)
            {
                var blocked = new List<(float X, float Z)>();
                float zone = ClaimGeometry.Zone;
                foreach (var s in World.StructuresIn(probe.MinX - zone, probe.MaxX + zone, probe.MinZ - zone, probe.MaxZ + zone))
                    if (s.Owner != builder && !BelongsTo(claim, s.Owner, s.Position) && World.IsActivePlayer(s.Owner)) blocked.Add((s.Position.x, s.Position.z));
                if (blocked.Count > 0)
                {
                    probe = claim.Clone();
                    grew = ClaimGeometry.GrowToCover(probe, p.x, p.x, p.z, p.z, index.Active, zones, blocked);
                }
            }
            if (!probe.Contains(p.x, p.z)) return Fit.Blocked;
            if (grew)
            {
                SetBounds(claim.Id, probe);
                Plugin.Log.LogDebug($"{claim.DisplayName} grew with its base to {probe.Width:0} x {probe.Depth:0} m.");
            }
            return Fit.Fits;
        }

        private static void Hint(ulong builder, Claim claim, Vector3 p, Fit why)
        {
            if (why == Fit.Full && claim.DistanceTo(p.x, p.z) > ClaimGeometry.Zone) return;
            bool full = why == Fit.Full;
            if (claim.OwnerId != builder && !(claim.IsServerOwned && claim.RoleOf(builder) == Role.Owner)) return;
            float now = Time.unscaledTime;
            if (LastHint.TryGetValue(builder, out float last) && now - last < HintEvery) return;
            LastHint[builder] = now;
            string key = !full ? "follow.blocked" : claim.IsServerOwned ? "follow.full_server" : CanFound(builder) ? "follow.full" : "follow.limit";
            Notify.Chat(builder, L.T(key, ("claim", claim.DisplayName), ("max", L.MaxSize), ("anchor", L.Anchor), ("count", MaxClaims),
                ("gap", $"{ClaimGeometry.Gap:0}")));
            BorderDisplay.ShowClaim(builder, claim);
        }

        private const float ShrinkAfter = 60f;
        private static readonly Dictionary<string, (float Due, ulong Tell)> PendingShrink = new Dictionary<string, (float, ulong)>();

        public static void Removed(Vector3 p, ulong remover)
        {
            var claim = Plugin.Store.Index.At(p.x, p.z);
            if (claim == null) return;
            PendingShrink[claim.Id] = (Time.unscaledTime + ShrinkAfter, claim.IsOurs(remover) ? remover : claim.OwnerId);
        }

        public static void ShrinkDue()
        {
            if (PendingShrink.Count == 0) return;
            float now = Time.unscaledTime;
            var due = new List<KeyValuePair<string, (float Due, ulong Tell)>>();
            foreach (var kv in PendingShrink)
                if (now >= kv.Value.Due) due.Add(kv);
            foreach (var kv in due)
            {
                PendingShrink.Remove(kv.Key);
                ShrinkToBase(kv.Key, kv.Value.Tell);
            }
        }

        private static bool Release(string claimId, ulong tell, ICollection<ulong> players)
        {
            PendingShrink.Remove(claimId);
            return ShrinkToBase(claimId, tell, players);
        }

        public static bool Separate(ulong owner, ulong leaver, List<string> stays)
        {
            bool released = false;
            foreach (var c in Plugin.Store.Index.Claims)
            {
                if (c.OwnerId != owner) continue;
                if (!c.Builders.Contains(leaver)) released |= Release(c.Id, owner, new[] { leaver });
                else if (!LetGo(c, leaver, out bool cut)) stays.Add(c.DisplayName);
                else released |= cut;
            }
            return released;
        }

        private static bool LetGo(Claim claim, ulong leaver, out bool cut)
        {
            var theirs = new List<(float X, float Z)>();
            var ours = new List<(float X, float Z)>();
            var parts = new Dictionary<ulong, int>();
            if (claim.IsActive)
                foreach (var s in World.StructuresIn(claim.MinX, claim.MaxX, claim.MinZ, claim.MaxZ))
                {
                    if (s.Owner == leaver) { theirs.Add((s.Position.x, s.Position.z)); continue; }
                    if (!claim.IsOurs(s.Owner)) continue;
                    ours.Add((s.Position.x, s.Position.z));
                    parts.TryGetValue(s.Owner, out int count);
                    parts[s.Owner] = count + 1;
                }
            int most = 0;
            foreach (int count in parts.Values) most = Math.Max(most, count);
            cut = theirs.Count >= SharedBase.MinParts && !SharedBase.IsSmall(theirs.Count, most);
            if (cut)
            {
                var smaller = ClaimGeometry.CutOut(claim, theirs, ours, SharedBase.MinParts);
                if (smaller == null) return false;
                SetBounds(claim.Id, smaller);
                Plugin.Log.LogInfo($"{claim.DisplayName} was cut back to {smaller.Width:0} x {smaller.Depth:0} m, without the part that {World.NameOf(leaver)} built.");
            }
            Plugin.Store.Update(claim.Id, c => c.Builders.Remove(leaver));
            return true;
        }

        private static bool ShrinkToBase(string claimId, ulong tell, ICollection<ulong> without = null)
        {
            var live = Plugin.Store.Index.FindById(claimId);
            if (live == null || !live.IsActive) return false;
            var standing = new List<(float X, float Z)>();
            foreach (var s in World.StructuresIn(live.MinX, live.MaxX, live.MinZ, live.MaxZ))
                if (without == null || !without.Contains(s.Owner)) standing.Add((s.Position.x, s.Position.z));
            var probe = live.Clone();
            if (!ClaimGeometry.ShrinkToBase(probe, standing)) return false;
            Plugin.Store.Update(claimId, c => { c.MinX = probe.MinX; c.MaxX = probe.MaxX; c.MinZ = probe.MinZ; c.MaxZ = probe.MaxZ; });
            Plugin.Log.LogInfo($"{live.DisplayName} shrank with its base to {probe.Width:0} x {probe.Depth:0} m.");
            if (!Notify.IsHere(tell)) return true;
            Notify.Chat(tell, L.T("shrink.done", ("claim", live.DisplayName), ("w", $"{probe.Width:0}"), ("d", $"{probe.Depth:0}")));
            BorderDisplay.ShowClaim(tell, Plugin.Store.Index.FindById(claimId));
            return true;
        }

        public static void Reset()
        {
            LastHint.Clear();
            PendingShrink.Clear();
        }

        private static void SetBounds(string claimId, Claim bounds)
        {
            Plugin.Store.Batch(list =>
            {
                var live = list.Find(x => x.Id == claimId);
                if (live == null) return false;
                live.MinX = bounds.MinX; live.MaxX = bounds.MaxX; live.MinZ = bounds.MinZ; live.MaxZ = bounds.MaxZ;
                CutBackAbandoned(list, live);
                return true;
            });
        }

        private static void CutBackAbandoned(List<Claim> live, Claim active)
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var c = live[i];
                if (c.IsActive || c.Id == active.Id) continue;
                if (ClaimGeometry.Apart(c, active)) continue;
                if (!ClaimGeometry.ShrinkToClear(c, active))
                {
                    Plugin.Log.LogInfo($"Abandoned {c.DisplayName} dissolved: no room left next to {active.DisplayName}.");
                    Markers.DestroyBeacon(c.MarkerId);
                    live.RemoveAt(i);
                }
            }
        }

        public static bool Reactivate(Claim claim)
        {
            if (!CanFound(claim.OwnerId)) return false;
            Plugin.Store.Batch(list =>
            {
                var c = list.Find(x => x.Id == claim.Id);
                if (c == null) return false;
                foreach (var other in list)
                {
                    if (!other.IsActive || other.Id == c.Id) continue;
                    if (ClaimGeometry.Apart(c, other)) continue;
                    if (!ClaimGeometry.ShrinkToClear(c, other))
                    {
                        Markers.DestroyBeacon(c.MarkerId);
                        list.Remove(c);
                        return true;
                    }
                }
                foreach (var s in StillForeign(c))
                {
                    var p = s.Position;
                    if (!ClaimGeometry.ShrinkToClear(c, p.x, p.x, p.z, p.z, 0f))
                    {
                        Markers.DestroyBeacon(c.MarkerId);
                        list.Remove(c);
                        return true;
                    }
                }
                c.State = ClaimState.Active;
                c.AbsentMinutes = 0;
                Markers.DestroyBeacon(c.MarkerId);
                c.MarkerId = 0;
                return true;
            });
            return true;
        }

        private static List<Structure> StillForeign(Claim c)
        {
            return World.ForeignActiveStructures(c.MinX, c.MaxX, c.MinZ, c.MaxZ, c.IsOurs)
                .GroupBy(s => s.OwnerClientId).Where(parts => parts.Count() >= SharedBase.MinParts).SelectMany(parts => parts).ToList();
        }

        public static Result TakeOver(Claim abandoned, ulong owner, string ownerName, long anchorId, Vector3 anchorAt)
        {
            if (!CanFound(owner)) return Result.Fail(L.T("eval.limit", ("max", MaxClaims)));

            var c = abandoned.Clone();
            ulong oldOwner = c.OwnerId;
            string oldName = c.DisplayName;
            c.OwnerId = owner;
            c.OwnerName = ownerName;
            c.Name = null;
            c.Members.Clear();
            c.Builders.Clear();
            c.Incidents.Clear();
            c.State = ClaimState.Active;
            c.AbsentMinutes = 0;
            if (anchorId != 0)
            {
                c.AnchorId = anchorId;
                c.AnchorX = anchorAt.x; c.AnchorY = anchorAt.y; c.AnchorZ = anchorAt.z;
            }

            foreach (var s in StillForeign(c))
            {
                var p = s.Position;
                if (!ClaimGeometry.ShrinkToClear(c, p.x, p.x, p.z, p.z, 0f))
                    return Result.Fail(L.T("takeover.foreign", ("player", World.NameOf(s.OwnerClientId))));
            }
            foreach (var other in Plugin.Store.Index.Active)
            {
                if (ClaimGeometry.Apart(c, other)) continue;
                if (!ClaimGeometry.ShrinkToClear(c, other))
                    return Result.Fail(L.T("takeover.too_close", ("claim", other.DisplayName)));
            }
            var problem = ClaimGeometry.Check(c, Plugin.Store.Index.Active, World.LandingZones());
            if (problem != null) return Result.Fail(L.Problem(problem) + ".");

            Markers.DestroyBeacon(abandoned.MarkerId);
            c.MarkerId = 0;
            Plugin.Store.Batch(list =>
            {
                int i = list.FindIndex(x => x.Id == c.Id);
                if (i < 0) return false;
                list[i] = c;
                return true;
            });
            Plugin.Log.LogInfo($"{oldName} taken over by {ownerName} ({owner}).");
            NewOwner(c.Id, oldName, oldOwner, owner, ownerName, abandoned.Builders);
            Notify.Tell(oldOwner, L.T("takeover.notice", ("claim", oldName), ("player", ownerName), ("days", Plugin.Settings.ClaimExpiryDays.Value)));
            return new Result { Success = true, TookOver = true, Claim = Plugin.Store.Index.FindById(c.Id), Message = L.T("takenover.title", ("claim", c.DisplayName)) };
        }

        public static int NewOwner(string claimId, string claimName, ulong oldOwner, ulong newOwner, string newName, IEnumerable<ulong> oldBuilders)
        {
            var claim = Plugin.Store.Index.FindById(claimId);
            if (claim == null) return 0;
            int moved = World.GiveStructures(claim, oldOwner, newOwner);
            var before = new HashSet<ulong>(Plugin.Store.Friends.Of(oldOwner));
            before.UnionWith(oldBuilders);
            var lost = new List<ulong>();
            foreach (var id in before)
                if (!claim.IsOurs(id)) lost.Add(id);
            if (lost.Count > 0) Release(claimId, newOwner, lost);
            string lostText = claim.IsServerOwned ? "owner.lost_server" : "owner.lost";
            foreach (var f in lost) Notify.Tell(f, L.T(lostText, ("claim", claimName), ("player", newName)));
            Plugin.Log.LogInfo($"{claimName}: {moved} structure(s) of {oldOwner} belong to {newName} ({newOwner}) now; "
                               + $"{lost.Count} friend(s) and co-builder(s) of the old owner have no rights there any more.");
            return moved;
        }

        public static Structure HandOver(Claim claim, long removedAnchorId)
        {
            var others = World.AnchorsIn(claim, removedAnchorId);
            if (others.Count == 0)
            {
                Plugin.Store.Remove(claim.Id);
                return null;
            }
            var next = others[0];
            var p = next.Position;
            Plugin.Store.Update(claim.Id, c =>
            {
                c.AnchorId = next.ReferenceId;
                c.AnchorX = p.x; c.AnchorY = p.y; c.AnchorZ = p.z;
            });
            return next;
        }
    }
}
