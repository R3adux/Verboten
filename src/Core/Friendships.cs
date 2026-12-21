using System.Collections.Generic;
using System.Xml.Serialization;

namespace Verboten.Core
{
    public sealed class Friendship
    {
        [XmlAttribute] public ulong A;
        [XmlAttribute] public ulong B;
    }

    public sealed class Friendships
    {
        public static readonly Friendships None = new Friendships(new Dictionary<ulong, HashSet<ulong>>());

        private static readonly HashSet<ulong> Nobody = new HashSet<ulong>();
        private readonly Dictionary<ulong, HashSet<ulong>> _of;

        private Friendships(Dictionary<ulong, HashSet<ulong>> of) { _of = of; }

        public static Friendships From(IEnumerable<Friendship> saved)
        {
            var of = new Dictionary<ulong, HashSet<ulong>>();
            if (saved != null)
                foreach (var f in saved)
                    if (f != null && Valid(f.A, f.B)) { Link(of, f.A, f.B); Link(of, f.B, f.A); }
            return of.Count == 0 ? None : new Friendships(of);
        }

        public bool Are(ulong a, ulong b) => a != b && _of.TryGetValue(a, out var set) && set.Contains(b);

        public IEnumerable<ulong> Of(ulong player) => _of.TryGetValue(player, out var set) ? set : Nobody;

        public int Count
        {
            get
            {
                int links = 0;
                foreach (var set in _of.Values) links += set.Count;
                return links / 2;
            }
        }

        public Friendships With(ulong a, ulong b)
        {
            if (!Valid(a, b) || Are(a, b)) return this;
            var of = Copy();
            Link(of, a, b);
            Link(of, b, a);
            return new Friendships(of);
        }

        public Friendships Without(ulong a, ulong b)
        {
            if (!Are(a, b)) return this;
            var of = Copy();
            Unlink(of, a, b);
            Unlink(of, b, a);
            return of.Count == 0 ? None : new Friendships(of);
        }

        public List<Friendship> ToList()
        {
            var list = new List<Friendship>();
            foreach (var kv in _of)
                foreach (var other in kv.Value)
                    if (kv.Key < other) list.Add(new Friendship { A = kv.Key, B = other });
            return list;
        }

        private static bool Valid(ulong a, ulong b) => a != 0 && b != 0 && a != b;

        private Dictionary<ulong, HashSet<ulong>> Copy()
        {
            var of = new Dictionary<ulong, HashSet<ulong>>(_of.Count + 2);
            foreach (var kv in _of) of[kv.Key] = new HashSet<ulong>(kv.Value);
            return of;
        }

        private static void Link(Dictionary<ulong, HashSet<ulong>> of, ulong from, ulong to)
        {
            if (!of.TryGetValue(from, out var set)) of[from] = set = new HashSet<ulong>();
            set.Add(to);
        }

        private static void Unlink(Dictionary<ulong, HashSet<ulong>> of, ulong from, ulong to)
        {
            if (!of.TryGetValue(from, out var set)) return;
            set.Remove(to);
            if (set.Count == 0) of.Remove(from);
        }
    }
}
