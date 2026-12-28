using System.Collections.Generic;
using System.Xml.Serialization;

namespace Verboten.Core
{
    public sealed class Friendship
    {
        [XmlAttribute] public ulong A;
        [XmlAttribute] public ulong B;
    }

    public sealed class GuestEntry
    {
        [XmlAttribute] public ulong Owner;
        [XmlAttribute] public ulong Guest;
    }

    public sealed class Friendships
    {
        public static readonly Friendships None = new Friendships(new Dictionary<ulong, HashSet<ulong>>(), new Dictionary<ulong, HashSet<ulong>>());

        private static readonly HashSet<ulong> Nobody = new HashSet<ulong>();
        private readonly Dictionary<ulong, HashSet<ulong>> _of, _guests;

        private Friendships(Dictionary<ulong, HashSet<ulong>> of, Dictionary<ulong, HashSet<ulong>> guests) { _of = of; _guests = guests; }

        public static Friendships From(IEnumerable<Friendship> saved, IEnumerable<GuestEntry> savedGuests = null)
        {
            var of = new Dictionary<ulong, HashSet<ulong>>();
            var guests = new Dictionary<ulong, HashSet<ulong>>();
            if (saved != null)
                foreach (var f in saved)
                    if (f != null && Valid(f.A, f.B)) { Link(of, f.A, f.B); Link(of, f.B, f.A); }
            if (savedGuests != null)
                foreach (var g in savedGuests)
                    if (g != null && Valid(g.Owner, g.Guest)) Link(guests, g.Owner, g.Guest);
            return Of(of, guests);
        }

        private static Friendships Of(Dictionary<ulong, HashSet<ulong>> of, Dictionary<ulong, HashSet<ulong>> guests) =>
            of.Count == 0 && guests.Count == 0 ? None : new Friendships(of, guests);

        public bool Are(ulong a, ulong b) => a != b && _of.TryGetValue(a, out var set) && set.Contains(b);

        public IEnumerable<ulong> Of(ulong player) => _of.TryGetValue(player, out var set) ? set : Nobody;

        public bool IsGuest(ulong owner, ulong player) => _guests.TryGetValue(owner, out var set) && set.Contains(player);

        public IEnumerable<ulong> GuestsOf(ulong owner) => _guests.TryGetValue(owner, out var set) ? set : Nobody;

        public IEnumerable<ulong> HostsOf(ulong player)
        {
            foreach (var kv in _guests)
                if (kv.Value.Contains(player)) yield return kv.Key;
        }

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
            var of = Copy(_of);
            Link(of, a, b);
            Link(of, b, a);
            return new Friendships(of, _guests);
        }

        public Friendships Without(ulong a, ulong b)
        {
            if (!Are(a, b)) return this;
            var of = Copy(_of);
            Unlink(of, a, b);
            Unlink(of, b, a);
            return Of(of, _guests);
        }

        public Friendships WithGuest(ulong owner, ulong guest)
        {
            if (!Valid(owner, guest) || IsGuest(owner, guest)) return this;
            var guests = Copy(_guests);
            Link(guests, owner, guest);
            return new Friendships(_of, guests);
        }

        public Friendships WithoutGuests(ulong a, ulong b)
        {
            if (!IsGuest(a, b) && !IsGuest(b, a)) return this;
            var guests = Copy(_guests);
            Unlink(guests, a, b);
            Unlink(guests, b, a);
            return Of(_of, guests);
        }

        public List<Friendship> ToList()
        {
            var list = new List<Friendship>();
            foreach (var kv in _of)
                foreach (var other in kv.Value)
                    if (kv.Key < other) list.Add(new Friendship { A = kv.Key, B = other });
            return list;
        }

        public List<GuestEntry> GuestList()
        {
            var list = new List<GuestEntry>();
            foreach (var kv in _guests)
                foreach (var guest in kv.Value) list.Add(new GuestEntry { Owner = kv.Key, Guest = guest });
            return list;
        }

        private static bool Valid(ulong a, ulong b) => a != 0 && b != 0 && a != b;

        private static Dictionary<ulong, HashSet<ulong>> Copy(Dictionary<ulong, HashSet<ulong>> links)
        {
            var copy = new Dictionary<ulong, HashSet<ulong>>(links.Count + 2);
            foreach (var kv in links) copy[kv.Key] = new HashSet<ulong>(kv.Value);
            return copy;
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
