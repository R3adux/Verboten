using System;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace Verboten.Core
{
    public sealed class ClaimMember
    {
        [XmlAttribute] public ulong SteamId;
        [XmlAttribute] public Role Role = Role.Guest;
        [XmlAttribute] public string Name;
    }

    public struct Box
    {
        public float MinX, MaxX, MinZ, MaxZ;
        public Box(float minX, float maxX, float minZ, float maxZ) { MinX = minX; MaxX = maxX; MinZ = minZ; MaxZ = maxZ; }

        public bool Near(float x, float z, float buffer) =>
            x >= MinX - buffer && x <= MaxX + buffer && z >= MinZ - buffer && z <= MaxZ + buffer;

        public bool Overlaps(Box o) => MinX < o.MaxX && o.MinX < MaxX && MinZ < o.MaxZ && o.MinZ < MaxZ;

        public float GapTo(Box o)
        {
            float dx = Math.Max(0f, Math.Max(o.MinX - MaxX, MinX - o.MaxX));
            float dz = Math.Max(0f, Math.Max(o.MinZ - MaxZ, MinZ - o.MaxZ));
            return Math.Max(dx, dz);
        }

        public float DistanceTo(float x, float z)
        {
            float dx = Math.Max(0f, Math.Max(MinX - x, x - MaxX));
            float dz = Math.Max(0f, Math.Max(MinZ - z, z - MaxZ));
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }

    public sealed class Incident
    {
        [XmlAttribute] public long Minute;
        [XmlAttribute] public string Text;
    }

    public enum ClaimState
    {
        Active,
        Abandoned,
    }

    public enum Side { North, East, South, West }

    public sealed class Claim
    {
        public const int MaxNameLength = 32;
        public const int MaxIncidents = 20;

        public const ulong ServerOwner = 1UL << 32;

        public static Func<ulong, bool> IsServerAdmin = _ => false;

        public static Func<string> ServerName = () => "Server";
        public static Func<string> ServerDefaultName = () => "Server base";

        [XmlAttribute] public string Id = Guid.NewGuid().ToString("N");
        [XmlAttribute] public string Name;
        [XmlAttribute] public ulong OwnerId;
        [XmlAttribute]
        public string OwnerName
        {
            get => IsServerOwned ? ServerName() : _ownerName;
            set => _ownerName = value;
        }
        private string _ownerName;
        [XmlAttribute] public ClaimState State = ClaimState.Active;

        [XmlAttribute] public long AnchorId;
        [XmlAttribute] public long MarkerId;
        [XmlAttribute] public float AnchorX;
        [XmlAttribute] public float AnchorY;
        [XmlAttribute] public float AnchorZ;

        [XmlAttribute] public float MinX;
        [XmlAttribute] public float MaxX;
        [XmlAttribute] public float MinZ;
        [XmlAttribute] public float MaxZ;

        [XmlAttribute] public int AbsentMinutes;

        [XmlElement("Member")] public List<ClaimMember> Members = new List<ClaimMember>();
        [XmlElement("Builder")] public List<ulong> Builders = new List<ulong>();
        [XmlElement("Incident")] public List<Incident> Incidents = new List<Incident>();

        [XmlIgnore] public Friendships Friends = Friendships.None;

        public bool IsActive => State == ClaimState.Active;
        public bool IsServerOwned => OwnerId == ServerOwner;
        public float Width => MaxX - MinX;
        public float Depth => MaxZ - MinZ;
        public Box Bounds => new Box(MinX, MaxX, MinZ, MaxZ);

        public static Func<string, string> DefaultName = owner => $"{owner}'s base";

        public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : IsServerOwned ? ServerDefaultName() : DefaultName(OwnerName);

        public float Reach(Side side)
        {
            switch (side)
            {
                case Side.North: return AnchorZ - MinZ;
                case Side.South: return MaxZ - AnchorZ;
                case Side.East: return AnchorX - MinX;
                default: return MaxX - AnchorX;
            }
        }

        public bool Contains(float x, float z) => Near(x, z, 0f);

        public bool Near(float x, float z, float buffer) => Bounds.Near(x, z, buffer);

        public bool Overlaps(Claim other) => Bounds.Overlaps(other.Bounds);

        public float GapTo(Claim other) => Bounds.GapTo(other.Bounds);

        public float DistanceTo(float x, float z) => Bounds.DistanceTo(x, z);

        public ClaimMember FindMember(ulong steamId)
        {
            foreach (var m in Members)
                if (m.SteamId == steamId) return m;
            return null;
        }

        public Role RoleOf(ulong steamId)
        {
            if (steamId == 0) return Role.None;
            if (steamId == OwnerId) return Role.Owner;
            if (IsServerOwned) return IsServerAdmin(steamId) ? Role.Owner : Role.Guest;
            if (Friends != null && Friends.Are(OwnerId, steamId)) return Role.Friend;
            if (Builders.Contains(steamId)) return Role.Builder;
            return FindMember(steamId) != null || (Friends != null && Friends.IsGuest(OwnerId, steamId)) ? Role.Guest : Role.None;
        }

        public bool IsOurs(ulong steamId)
        {
            var role = RoleOf(steamId);
            return role == Role.Owner || role == Role.Friend || role == Role.Builder;
        }

        public List<ulong> GuestIds()
        {
            var guests = new List<ulong>();
            foreach (var m in Members) guests.Add(m.SteamId);
            if (Friends != null)
                foreach (var id in Friends.GuestsOf(OwnerId))
                    if (!guests.Contains(id)) guests.Add(id);
            return guests;
        }

        public Permission PermissionsOf(ulong steamId) => IsActive ? Roles.Of(RoleOf(steamId)) : Permission.All;

        public bool HasGuardianOnline(Func<ulong, bool> isOnline)
        {
            if (isOnline(OwnerId)) return true;
            if (Friends != null)
                foreach (var f in Friends.Of(OwnerId))
                    if (isOnline(f)) return true;
            return Builders.Exists(b => isOnline(b));
        }

        public void AddIncident(long minute, string text)
        {
            Incidents.Add(new Incident { Minute = minute, Text = text });
            while (Incidents.Count > MaxIncidents) Incidents.RemoveAt(0);
        }

        public static Claim Create(ulong ownerId, string ownerName, float x, float y, float z, long anchorId, float startReach) =>
            new Claim
            {
                OwnerId = ownerId,
                OwnerName = ownerName,
                AnchorId = anchorId,
                AnchorX = x, AnchorY = y, AnchorZ = z,
                MinX = x - startReach, MaxX = x + startReach,
                MinZ = z - startReach, MaxZ = z + startReach,
            };

        public Claim Clone()
        {
            var copy = (Claim)MemberwiseClone();
            copy.Members = new List<ClaimMember>();
            foreach (var m in Members)
                copy.Members.Add(new ClaimMember { SteamId = m.SteamId, Role = m.Role, Name = m.Name });
            copy.Builders = new List<ulong>(Builders);
            copy.Incidents = new List<Incident>();
            foreach (var i in Incidents)
                copy.Incidents.Add(new Incident { Minute = i.Minute, Text = i.Text });
            return copy;
        }

        public static string CleanName(string name)
        {
            string result = Plain(name, keepTags: false)?.Trim();
            if (string.IsNullOrEmpty(result)) return null;
            if (result.Length > MaxNameLength)
            {
                int cut = MaxNameLength;
                if (char.IsHighSurrogate(result[cut - 1])) cut--;
                result = result.Substring(0, cut).TrimEnd();
            }
            return result;
        }

        public static string OneLine(string text) => Plain(text, keepTags: true);

        private static string Plain(string text, bool keepTags)
        {
            if (text == null) return null;
            var chars = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) chars.Append(c).Append(text[++i]);
                    continue;
                }
                if (char.IsLowSurrogate(c) || !System.Xml.XmlConvert.IsXmlChar(c)) continue;
                if (!keepTags && (c == '<' || c == '>')) continue;
                var category = char.GetUnicodeCategory(c);
                if (category == System.Globalization.UnicodeCategory.Format) continue;
                bool lineBreak = category == System.Globalization.UnicodeCategory.Control
                                 || category == System.Globalization.UnicodeCategory.LineSeparator
                                 || category == System.Globalization.UnicodeCategory.ParagraphSeparator;
                chars.Append(lineBreak || char.IsWhiteSpace(c) ? ' ' : c);
            }
            return chars.ToString();
        }
    }
}
