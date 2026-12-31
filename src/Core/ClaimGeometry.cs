using System;
using System.Collections.Generic;

namespace Verboten.Core
{
    public struct LandingZone
    {
        public float X;
        public float Z;
        public float SpawnRadius;
        public float ProtectedRadius => SpawnRadius + ClaimGeometry.LandingMargin;
        public float ClaimRadius => SpawnRadius + ClaimGeometry.LandingClaimMargin;
    }

    public static class ClaimGeometry
    {
        public const float StartReach = 5f;
        public const float MinReach = 5f;
        public const float MaxReach = 45f;
        public const float MaxSpan = 50f;
        public const float Gap = 10f;
        public const float Zone = 10f;
        public const float LandingMargin = 20f;
        public const float LandingClaimMargin = 10f;
        public const float BaseMargin = 5f;

        private static readonly Claim[] NoClaims = new Claim[0];
        private static readonly LandingZone[] NoZones = new LandingZone[0];

        public sealed class Problem
        {
            public string Reason;
            public string Key;
            public int Meters;
            public string Other;
            public float MoveX;
            public float MoveZ;
        }

        public static Problem Check(Claim claim, IEnumerable<Claim> activeOthers, IEnumerable<LandingZone> zones,
            IReadOnlyDictionary<string, float> closer = null)
        {
            foreach (var z in zones)
            {
                float d = claim.DistanceTo(z.X, z.Z);
                if (d >= z.ClaimRadius) continue;
                float need = z.ClaimRadius - d;
                Away(claim.AnchorX - z.X, claim.AnchorZ - z.Z, need, out float mx, out float mz);
                return new Problem
                {
                    Reason = $"{Round(need)} m too close to the landing zone",
                    Key = "problem.landing", Meters = Round(need),
                    MoveX = mx, MoveZ = mz,
                };
            }
            foreach (var other in activeOthers)
            {
                if (other == null || other.Id == claim.Id) continue;
                if (MayTouch(claim, other))
                {
                    if (!claim.Overlaps(other)) continue;
                    return new Problem
                    {
                        Reason = $"overlaps {other.DisplayName}",
                        Key = "problem.gap", Meters = 1, Other = other.DisplayName,
                    };
                }
                float gap = claim.GapTo(other), required = Gap;
                if (closer != null && closer.TryGetValue(other.Id, out float was)) required = Math.Min(required, was);
                if (gap >= required && !claim.Overlaps(other)) continue;
                float need = Gap - gap;
                float cx = (claim.MinX + claim.MaxX) / 2f - (other.MinX + other.MaxX) / 2f;
                float cz = (claim.MinZ + claim.MaxZ) / 2f - (other.MinZ + other.MaxZ) / 2f;
                float overlapX = Math.Min(claim.MaxX, other.MaxX) - Math.Max(claim.MinX, other.MinX) + Gap;
                float overlapZ = Math.Min(claim.MaxZ, other.MaxZ) - Math.Max(claim.MinZ, other.MinZ) + Gap;
                float mx = 0f, mz = 0f;
                if (overlapX <= overlapZ) { need = Math.Max(need, overlapX); mx = cx >= 0 ? need : -need; }
                else { need = Math.Max(need, overlapZ); mz = cz >= 0 ? need : -need; }
                return new Problem
                {
                    Reason = $"{Round(need)} m too close to {other.DisplayName} (claims need {Gap:0} m between them)",
                    Key = "problem.gap", Meters = Round(need), Other = other.DisplayName,
                    MoveX = mx, MoveZ = mz,
                };
            }
            return null;
        }

        private static void Away(float dx, float dz, float meters, out float mx, out float mz)
        {
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.01f) { mx = meters; mz = 0f; return; }
            mx = dx / len * meters;
            mz = dz / len * meters;
        }

        private static int Round(float meters) => Math.Max(1, (int)Math.Ceiling(meters));

        public static string Compass(float dx, float dz)
        {
            if (Math.Abs(dx) < 0.01f && Math.Abs(dz) < 0.01f) return "";
            double angle = Math.Atan2(-dx, -dz) * 180.0 / Math.PI;
            if (angle < 0) angle += 360.0;
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            return names[(int)Math.Round(angle / 45.0) % 8];
        }

        public static Problem StartAround(Claim claim, IReadOnlyList<Claim> activeOthers, IReadOnlyList<LandingZone> zones)
        {
            float x = claim.AnchorX, z = claim.AnchorZ;
            var start = claim.Clone();
            start.MinX = start.MaxX = x;
            start.MinZ = start.MaxZ = z;
            var problem = Check(start, activeOthers, zones);
            if (problem != null) return problem;
            GrowToCover(start, x, x, z, z, activeOthers, zones, null);
            claim.MinX = start.MinX; claim.MaxX = start.MaxX;
            claim.MinZ = start.MinZ; claim.MaxZ = start.MaxZ;
            return null;
        }

        public static bool GrowToCover(Claim claim, float minX, float maxX, float minZ, float maxZ,
            IReadOnlyList<Claim> activeOthers, IReadOnlyList<LandingZone> zones, IReadOnlyList<(float X, float Z)> blocked)
        {
            var keep = new List<(float X, float Z, float Distance)>();
            if (blocked != null)
                foreach (var b in blocked)
                    if (!claim.Contains(b.X, b.Z)) keep.Add((b.X, b.Z, claim.Near(b.X, b.Z, Zone) ? 0f : Zone));

            Dictionary<string, float> closer = null;
            foreach (var o in activeOthers)
            {
                if (o == null || o.Id == claim.Id || MayTouch(claim, o) || claim.Overlaps(o)) continue;
                float g = claim.GapTo(o);
                if (g >= Gap) continue;
                if (closer == null) closer = new Dictionary<string, float>();
                closer[o.Id] = g;
            }

            float[] want =
            {
                Math.Min(Math.Max(claim.MaxX, maxX + BaseMargin), claim.AnchorX + MaxReach),
                Math.Max(Math.Min(claim.MinX, minX - BaseMargin), claim.AnchorX - MaxReach),
                Math.Min(Math.Max(claim.MaxZ, maxZ + BaseMargin), claim.AnchorZ + MaxReach),
                Math.Max(Math.Min(claim.MinZ, minZ - BaseMargin), claim.AnchorZ - MaxReach),
            };
            bool changed = false, progress = true;
            while (progress)
            {
                progress = false;
                for (int edge = 0; edge < 4; edge++)
                {
                    float current = GetEdge(claim, edge);
                    bool up = edge % 2 == 0;
                    float left = up ? want[edge] - current : current - want[edge];
                    if (left <= 0.001f) continue;
                    float step = Math.Min(1f, left);
                    SetEdge(claim, edge, up ? current + step : current - step);
                    if (Fits(claim, activeOthers, zones, keep, closer)) { changed = progress = true; continue; }
                    SetEdge(claim, edge, current);
                    float touch = ToTouching(claim, edge, current, activeOthers);
                    if (touch > 0.001f && touch < step)
                    {
                        SetEdge(claim, edge, up ? current + touch : current - touch);
                        if (Fits(claim, activeOthers, zones, keep, closer)) changed = progress = true;
                        else SetEdge(claim, edge, current);
                    }
                    want[edge] = GetEdge(claim, edge);
                }
            }
            return changed;
        }

        public static bool GrowToEach(Claim claim, IEnumerable<(float X, float Z)> standing,
            IReadOnlyList<Claim> activeOthers, IReadOnlyList<LandingZone> zones, IReadOnlyList<(float X, float Z)> blocked)
        {
            var nearestFirst = new List<(float X, float Z, float Distance)>();
            foreach (var (x, z) in standing) nearestFirst.Add((x, z, claim.DistanceTo(x, z)));
            nearestFirst.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            bool grew = false;
            foreach (var (x, z, _) in nearestFirst)
            {
                if (!claim.Contains(x, z) && !CouldReach(claim, x, z)) continue;
                var probe = claim.Clone();
                if (!GrowToCover(probe, x, x, z, z, activeOthers, zones, blocked) || !probe.Contains(x, z)) continue;
                claim.MinX = probe.MinX; claim.MaxX = probe.MaxX;
                claim.MinZ = probe.MinZ; claim.MaxZ = probe.MaxZ;
                grew = true;
            }
            return grew;
        }

        private static float ToTouching(Claim claim, int edge, float current, IReadOnlyList<Claim> others)
        {
            float best = 0f;
            foreach (var o in others)
            {
                if (o == null || o.Id == claim.Id || !MayTouch(claim, o)) continue;
                bool besideX = o.MinZ < claim.MaxZ && claim.MinZ < o.MaxZ, besideZ = o.MinX < claim.MaxX && claim.MinX < o.MaxX;
                if (edge < 2 ? !besideX : !besideZ) continue;
                float d = edge == 0 ? o.MinX - current : edge == 1 ? current - o.MaxX : edge == 2 ? o.MinZ - current : current - o.MaxZ;
                if (d > 0.001f && (best == 0f || d < best)) best = d;
            }
            return best;
        }

        public static bool CouldReach(Claim claim, float x, float z)
        {
            var probe = claim.Clone();
            GrowToCover(probe, x, x, z, z, NoClaims, NoZones, null);
            return probe.Contains(x, z);
        }

        public static bool ShrinkToBase(Claim claim, IEnumerable<(float X, float Z)> standing)
        {
            float minX = claim.AnchorX - StartReach, maxX = claim.AnchorX + StartReach;
            float minZ = claim.AnchorZ - StartReach, maxZ = claim.AnchorZ + StartReach;
            foreach (var (x, z) in standing)
            {
                if (!claim.Contains(x, z)) continue;
                minX = Math.Min(minX, x - BaseMargin); maxX = Math.Max(maxX, x + BaseMargin);
                minZ = Math.Min(minZ, z - BaseMargin); maxZ = Math.Max(maxZ, z + BaseMargin);
            }
            minX = Math.Max(minX, claim.MinX); maxX = Math.Min(maxX, claim.MaxX);
            minZ = Math.Max(minZ, claim.MinZ); maxZ = Math.Min(maxZ, claim.MaxZ);
            bool shrank = minX - claim.MinX >= 1f || claim.MaxX - maxX >= 1f || minZ - claim.MinZ >= 1f || claim.MaxZ - maxZ >= 1f;
            if (!shrank) return false;
            claim.MinX = minX; claim.MaxX = maxX; claim.MinZ = minZ; claim.MaxZ = maxZ;
            return true;
        }

        private static bool Fits(Claim c, IReadOnlyList<Claim> activeOthers, IReadOnlyList<LandingZone> zones,
            List<(float X, float Z, float Distance)> keep, IReadOnlyDictionary<string, float> closer)
        {
            if (c.Width > MaxSpan + 0.001f || c.Depth > MaxSpan + 0.001f) return false;
            foreach (var b in keep)
                if (c.Near(b.X, b.Z, b.Distance)) return false;
            return Check(c, activeOthers, zones, closer) == null;
        }

        private static float GetEdge(Claim c, int edge) =>
            edge == 0 ? c.MaxX : edge == 1 ? c.MinX : edge == 2 ? c.MaxZ : c.MinZ;

        private static void SetEdge(Claim c, int edge, float value)
        {
            switch (edge)
            {
                case 0: c.MaxX = value; break;
                case 1: c.MinX = value; break;
                case 2: c.MaxZ = value; break;
                default: c.MinZ = value; break;
            }
        }

        public static bool ShrinkToClear(Claim abandoned, float minX, float maxX, float minZ, float maxZ, float gap)
        {
            bool clear = gap > 0f ? abandoned.Bounds.GapTo(new Box(minX, maxX, minZ, maxZ)) >= gap && !OverlapsRect(abandoned, minX, maxX, minZ, maxZ)
                                  : !TouchesRect(abandoned, minX, maxX, minZ, maxZ);
            if (clear) return true;

            float extra = gap > 0f ? 0f : 0.01f;
            int best = -1;
            float bestValue = 0f, bestLoss = float.MaxValue;
            for (int edge = 0; edge < 4; edge++)
            {
                float current, value, reach, oldReach, length;
                switch (edge)
                {
                    case 0:
                        current = abandoned.MaxX; value = minX - gap - extra;
                        reach = value - abandoned.AnchorX; oldReach = current - abandoned.AnchorX; length = abandoned.Depth; break;
                    case 1:
                        current = abandoned.MinX; value = maxX + gap + extra;
                        reach = abandoned.AnchorX - value; oldReach = abandoned.AnchorX - current; length = abandoned.Depth; break;
                    case 2:
                        current = abandoned.MaxZ; value = minZ - gap - extra;
                        reach = value - abandoned.AnchorZ; oldReach = current - abandoned.AnchorZ; length = abandoned.Width; break;
                    default:
                        current = abandoned.MinZ; value = maxZ + gap + extra;
                        reach = abandoned.AnchorZ - value; oldReach = abandoned.AnchorZ - current; length = abandoned.Width; break;
                }
                if (reach >= oldReach || reach < MinReach) continue;
                float loss = (oldReach - reach) * length;
                if (loss < bestLoss) { best = edge; bestValue = value; bestLoss = loss; }
            }
            if (best < 0) return false;
            switch (best)
            {
                case 0: abandoned.MaxX = bestValue; break;
                case 1: abandoned.MinX = bestValue; break;
                case 2: abandoned.MaxZ = bestValue; break;
                default: abandoned.MinZ = bestValue; break;
            }
            return ShrinkToClear(abandoned, minX, maxX, minZ, maxZ, gap);
        }

        public static bool ShrinkToClear(Claim abandoned, Claim other) =>
            Apart(abandoned, other) ||
            ShrinkToClear(abandoned, other.MinX, other.MaxX, other.MinZ, other.MaxZ, Math.Max(GapBetween(abandoned, other), 0.001f));

        public static Claim CutOut(Claim claim, IReadOnlyList<(float X, float Z)> theirs, IReadOnlyList<(float X, float Z)> ours, int lessThan)
        {
            Claim best = null;
            int fewest = lessThan;
            for (int way = 0; way < 5; way++)
            {
                var cut = way < 4 ? CutEdge(claim, way, theirs) : CutEach(claim, theirs);
                if (cut == null) continue;
                int lost = 0;
                foreach (var (x, z) in ours)
                    if (claim.Contains(x, z) && !cut.Contains(x, z)) lost++;
                if (lost > fewest || (lost == fewest && (best == null || cut.Width * cut.Depth <= best.Width * best.Depth))) continue;
                best = cut;
                fewest = lost;
            }
            return best;
        }

        private static Claim CutEdge(Claim claim, int edge, IReadOnlyList<(float X, float Z)> theirs)
        {
            bool up = edge % 2 == 0;
            float anchor = edge < 2 ? claim.AnchorX : claim.AnchorZ, value = GetEdge(claim, edge);
            foreach (var (x, z) in theirs)
            {
                if (!claim.Contains(x, z)) continue;
                float at = edge < 2 ? x : z;
                value = up ? Math.Min(value, at - 0.01f) : Math.Max(value, at + 0.01f);
            }
            if ((up ? value - anchor : anchor - value) < MinReach) return null;
            var cut = claim.Clone();
            SetEdge(cut, edge, value);
            return cut;
        }

        private static Claim CutEach(Claim claim, IReadOnlyList<(float X, float Z)> theirs)
        {
            var cut = claim.Clone();
            var farthestFirst = new List<(float X, float Z)>(theirs);
            farthestFirst.Sort((a, b) => FromAnchor(claim, b).CompareTo(FromAnchor(claim, a)));
            foreach (var (x, z) in farthestFirst)
                if (!ShrinkToClear(cut, x, x, z, z, 0f)) return null;
            return cut;
        }

        private static float FromAnchor(Claim c, (float X, float Z) p) => Math.Max(Math.Abs(p.X - c.AnchorX), Math.Abs(p.Z - c.AnchorZ));

        public static float GapBetween(Claim a, Claim b) => MayTouch(a, b) ? 0f : Gap;

        public static bool MayTouch(Claim a, Claim b)
        {
            if (a.OwnerId == 0 || b.OwnerId == 0) return false;
            if (a.OwnerId == b.OwnerId) return true;
            return a.RoleOf(b.OwnerId) == Role.Friend || b.RoleOf(a.OwnerId) == Role.Friend;
        }

        public static bool Apart(Claim a, Claim b)
        {
            float gap = GapBetween(a, b);
            return !a.Overlaps(b) && (gap <= 0f || a.GapTo(b) >= gap);
        }

        private static bool OverlapsRect(Claim c, float minX, float maxX, float minZ, float maxZ) =>
            c.MinX < maxX && minX < c.MaxX && c.MinZ < maxZ && minZ < c.MaxZ;

        private static bool TouchesRect(Claim c, float minX, float maxX, float minZ, float maxZ) =>
            c.MinX <= maxX && minX <= c.MaxX && c.MinZ <= maxZ && minZ <= c.MaxZ;

        public static List<(float X, float Z)> OutlineCorners(IList<Box> parts)
        {
            var result = new List<(float X, float Z)>();
            var seen = new HashSet<(int, int)>();
            const float e = 0.05f;
            foreach (var p in parts)
                foreach (var (x, z) in new[] { (p.MinX, p.MinZ), (p.MaxX, p.MinZ), (p.MaxX, p.MaxZ), (p.MinX, p.MaxZ) })
                {
                    if (!seen.Add(((int)Math.Round(x * 10f), (int)Math.Round(z * 10f)))) continue;
                    bool a = Covered(parts, x - e, z - e), b = Covered(parts, x + e, z - e);
                    bool c = Covered(parts, x + e, z + e), d = Covered(parts, x - e, z + e);
                    int n = (a ? 1 : 0) + (b ? 1 : 0) + (c ? 1 : 0) + (d ? 1 : 0);
                    if (n == 1 || n == 3 || (n == 2 && a == c)) result.Add((x, z));
                }
            return result;
        }

        private static bool Covered(IList<Box> parts, float x, float z)
        {
            foreach (var p in parts)
                if (x > p.MinX && x < p.MaxX && z > p.MinZ && z < p.MaxZ) return true;
            return false;
        }

        public static List<List<Claim>> TouchingGroups(IList<Claim> claims)
        {
            var groups = new List<List<Claim>>();
            var done = new HashSet<string>();
            foreach (var c in claims)
            {
                if (!done.Add(c.Id)) continue;
                var group = new List<Claim> { c };
                for (int k = 0; k < group.Count; k++)
                    foreach (var o in claims)
                        if (!done.Contains(o.Id) && o.OwnerId == group[k].OwnerId && group[k].GapTo(o) <= 0.01f)
                        {
                            done.Add(o.Id);
                            group.Add(o);
                        }
                groups.Add(group);
            }
            return groups;
        }
    }
}
