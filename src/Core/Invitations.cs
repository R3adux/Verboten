using System.Collections.Generic;

namespace Verboten.Core
{
    public sealed class Invitations
    {
        public const float ValidFor = 300f;

        public sealed class Invite
        {
            public ulong Player;
            public string Name;
            public string ClaimId;
            public ulong From;
            public Role Role = Role.Friend;
            public ulong OwnerThen;
            public float Until;
        }

        private readonly Dictionary<ulong, Invite> _open = new Dictionary<ulong, Invite>();

        public Invite Open(ulong player, float now)
        {
            if (!_open.TryGetValue(player, out var invite)) return null;
            if (now <= invite.Until) return invite;
            _open.Remove(player);
            return null;
        }

        public bool LetsIn(ulong player, Claim claim, float now)
        {
            var invite = Open(player, now);
            if (invite == null || claim == null) return false;
            return invite.Role == Role.Owner ? invite.ClaimId == claim.Id : invite.From == claim.OwnerId;
        }

        public bool Add(Invite invite, float now)
        {
            if (Open(invite.Player, now) != null) return false;
            invite.Until = now + ValidFor;
            _open[invite.Player] = invite;
            return true;
        }

        public Invite Accept(ulong player, float now)
        {
            var invite = Open(player, now);
            if (invite != null) _open.Remove(player);
            return invite;
        }

        public void Drop(ulong a, ulong b)
        {
            if (_open.TryGetValue(a, out var toA) && toA.From == b) _open.Remove(a);
            if (_open.TryGetValue(b, out var toB) && toB.From == a) _open.Remove(b);
        }

        public void Clear() => _open.Clear();
    }
}
