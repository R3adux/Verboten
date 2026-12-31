using System;
using System.Collections.Generic;

namespace Verboten.Core
{
    public sealed class ClaimStore
    {
        private readonly List<Claim> _claims = new List<Claim>();
        private volatile ClaimIndex _index = ClaimIndex.Empty;
        private int _version;
        private Friendships _friends = Friendships.None;

        public event Action Changed;

        public ClaimIndex Index => _index;
        public bool Dirty { get; private set; }

        public Friendships Friends => _friends;

        public void Clear()
        {
            _claims.Clear();
            _friends = Friendships.None;
            Publish(dirty: false);
        }

        public void Load(IEnumerable<Claim> claims, IEnumerable<Friendship> friendships = null, IEnumerable<GuestEntry> guests = null)
        {
            _claims.Clear();
            _friends = Friendships.From(friendships, guests);
            foreach (var c in claims)
            {
                if (c == null) continue;
                if (c.Members == null) c.Members = new List<ClaimMember>();
                c.Members.RemoveAll(m => m == null);
                foreach (var m in c.Members) m.Role = Role.Guest;
                if (c.Builders == null) c.Builders = new List<ulong>();
                c.Builders.RemoveAll(id => id == 0 || id == c.OwnerId);
                if (c.Incidents == null) c.Incidents = new List<Incident>();
                if (string.IsNullOrEmpty(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                _claims.Add(c);
            }
            Publish(dirty: false);
        }

        public void Add(Claim claim)
        {
            _claims.Add(claim);
            Publish(dirty: true);
        }

        public bool Remove(string id)
        {
            int i = _claims.FindIndex(c => c.Id == id);
            if (i < 0) return false;
            _claims.RemoveAt(i);
            Publish(dirty: true);
            return true;
        }

        public bool Update(string id, Action<Claim> change)
        {
            var claim = _claims.Find(c => c.Id == id);
            if (claim == null) return false;
            change(claim);
            Publish(dirty: true);
            return true;
        }

        public void Batch(Func<List<Claim>, bool> change)
        {
            if (change(_claims)) Publish(dirty: true);
        }

        public bool SetFriends(ulong a, ulong b, bool friends)
        {
            var next = _friends.WithoutGuests(a, b);
            next = friends ? next.With(a, b) : next.Without(a, b);
            bool changed = !ReferenceEquals(next, _friends);
            foreach (var c in _claims)
                if (c.OwnerId == a) changed |= c.Members.RemoveAll(m => m.SteamId == b) > 0;
                else if (c.OwnerId == b) changed |= c.Members.RemoveAll(m => m.SteamId == a) > 0;
            if (!changed) return false;
            _friends = next;
            Publish(dirty: true);
            return true;
        }

        public bool AddGuest(ulong owner, ulong guest)
        {
            var next = _friends.WithGuest(owner, guest);
            if (ReferenceEquals(next, _friends)) return false;
            _friends = next;
            Publish(dirty: true);
            return true;
        }

        public List<Claim> CopyForSave()
        {
            var list = new List<Claim>(_claims.Count);
            foreach (var c in _claims) list.Add(c.Clone());
            Dirty = false;
            return list;
        }

        private void Publish(bool dirty)
        {
            var clones = new List<Claim>(_claims.Count);
            foreach (var c in _claims)
            {
                c.Friends = _friends;
                clones.Add(c.Clone());
            }
            _index = new ClaimIndex(clones, ++_version);
            if (dirty) Dirty = true;
            Changed?.Invoke();
        }
    }
}
