using System;
using System.Collections.Generic;

namespace Verboten.Core
{
    public sealed class SharedBase
    {
        public const float Link = 5f;
        public const int MinParts = 5;
        public const int Share = 3;

        private readonly HashSet<(float X, float Z)> _spots = new HashSet<(float X, float Z)>();
        private readonly Dictionary<ulong, int> _parts = new Dictionary<ulong, int>();

        public static SharedBase Around(float x, float z, IEnumerable<(float X, float Z, ulong Owner)> parts)
        {
            var building = new SharedBase();
            var cells = new Dictionary<(int, int), List<(float X, float Z, ulong Owner)>>();
            var open = new Queue<(float X, float Z, ulong Owner)>();
            foreach (var p in parts)
            {
                float dx = Math.Abs(p.X - x), dz = Math.Abs(p.Z - z);
                if (dx > ClaimGeometry.MaxReach || dz > ClaimGeometry.MaxReach) continue;
                if (dx <= ClaimGeometry.StartReach && dz <= ClaimGeometry.StartReach) { open.Enqueue(p); continue; }
                var cell = (CellOf(p.X), CellOf(p.Z));
                if (!cells.TryGetValue(cell, out var list)) cells[cell] = list = new List<(float X, float Z, ulong Owner)>();
                list.Add(p);
            }
            while (open.Count > 0)
            {
                var p = open.Dequeue();
                building._parts[p.Owner] = building.PartsOf(p.Owner) + 1;
                if (!building._spots.Add((p.X, p.Z))) continue;
                int cx = CellOf(p.X), cz = CellOf(p.Z);
                for (int i = cx - 1; i <= cx + 1; i++)
                    for (int j = cz - 1; j <= cz + 1; j++)
                    {
                        if (!cells.TryGetValue((i, j), out var near)) continue;
                        for (int k = near.Count - 1; k >= 0; k--)
                        {
                            var q = near[k];
                            if (Math.Abs(q.X - p.X) > Link || Math.Abs(q.Z - p.Z) > Link) continue;
                            near.RemoveAt(k);
                            open.Enqueue(q);
                        }
                    }
            }
            return building;
        }

        private static int CellOf(float v) => (int)Math.Floor(v / Link);

        public bool Contains(float x, float z) => _spots.Contains((x, z));

        public int PartsOf(ulong owner) => _parts.TryGetValue(owner, out int count) ? count : 0;

        public IEnumerable<ulong> Builders => _parts.Keys;

        public List<ulong> BuildersBesides(ulong owner, Func<ulong, bool> counts)
        {
            var others = new List<ulong>();
            foreach (var kv in _parts)
                if (kv.Key != owner && kv.Value >= MinParts && counts(kv.Key)) others.Add(kv.Key);
            others.Sort((a, b) => PartsOf(a) != PartsOf(b) ? PartsOf(b).CompareTo(PartsOf(a)) : a.CompareTo(b));
            return others;
        }

        public static bool IsSmall(int parts, int largest) => parts * Share < largest;
    }
}
