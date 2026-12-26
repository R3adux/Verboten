using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;

namespace Verboten.Core
{
    public sealed class KnownPlayer
    {
        public const int MaxAddresses = 5;

        [XmlAttribute] public ulong SteamId;
        [XmlAttribute] public string Name;
        [XmlAttribute] public long LastSeenMinute;
        [XmlAttribute] public bool GuideShown;
        [XmlAttribute] public bool RulesShown;
        [XmlAttribute] public bool BorderShown;
        [XmlAttribute] public string PinHash;
        [XmlElement("Address")] public List<string> AddressHashes = new List<string>();
        [XmlElement("Notice")] public List<string> Notices = new List<string>();

        public void SetPin(string pin)
        {
            PinHash = Pin.Hash(SteamId, pin);
            AddressHashes.Clear();
        }

        public KnownPlayer Clone() => new KnownPlayer
        {
            SteamId = SteamId,
            Name = Name,
            LastSeenMinute = LastSeenMinute,
            GuideShown = GuideShown,
            RulesShown = RulesShown,
            BorderShown = BorderShown,
            PinHash = PinHash,
            AddressHashes = new List<string>(AddressHashes),
            Notices = new List<string>(Notices),
        };
    }

    public static class AddressHash
    {
        public static string Of(ulong steamId, string address)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes($"verboten:{steamId}:{address?.Trim()}"));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }

    public static class Pin
    {
        public const int MaxLength = 10;

        public static string Clean(string text)
        {
            string pin = text?.Trim();
            return string.IsNullOrEmpty(pin) || pin.Length > MaxLength ? null : pin;
        }

        public static string Hash(ulong steamId, string pin)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes($"verboten-pin:{steamId}:{pin}"));
                var sb = new StringBuilder(64);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool Matches(KnownPlayer player, string pin) =>
            player?.PinHash != null && pin != null && player.PinHash == Hash(player.SteamId, pin);
    }

    public sealed class KnownPlayerList
    {
        private readonly Dictionary<ulong, KnownPlayer> _players = new Dictionary<ulong, KnownPlayer>();

        public int Count => _players.Count;

        public void Clear() => _players.Clear();

        public void Load(IEnumerable<KnownPlayer> players)
        {
            _players.Clear();
            if (players == null) return;
            foreach (var p in players)
            {
                if (p == null || p.SteamId == 0) continue;
                if (p.AddressHashes == null) p.AddressHashes = new List<string>();
                if (p.Notices == null) p.Notices = new List<string>();
                _players[p.SteamId] = p;
            }
        }

        public List<KnownPlayer> CopyForSave()
        {
            var list = new List<KnownPlayer>(_players.Count);
            foreach (var p in _players.Values) list.Add(p.Clone());
            return list;
        }

        public KnownPlayer Get(ulong steamId) => _players.TryGetValue(steamId, out var p) ? p : null;

        public KnownPlayer GetOrAdd(ulong steamId)
        {
            if (!_players.TryGetValue(steamId, out var p)) _players[steamId] = p = new KnownPlayer { SteamId = steamId };
            return p;
        }

        public void Seen(ulong steamId, string name, long minute)
        {
            var p = GetOrAdd(steamId);
            p.LastSeenMinute = minute;
            string clean = Claim.CleanName(name);
            if (clean != null) p.Name = clean;
        }

        public List<KnownPlayer> FindByName(string name)
        {
            var found = new List<KnownPlayer>();
            if (string.IsNullOrWhiteSpace(name)) return found;
            foreach (var p in _players.Values)
                if (string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) found.Add(p);
            return found;
        }

        public long? MinutesAway(ulong steamId, long now) =>
            _players.TryGetValue(steamId, out var p) ? now - p.LastSeenMinute : (long?)null;

        public enum AddressSeen
        {
            FirstTime,
            Known,
            NewAddress,
        }

        public bool KnowsAddress(ulong steamId, string addressHash) =>
            _players.TryGetValue(steamId, out var p) && addressHash != null && p.AddressHashes.Contains(addressHash);

        public AddressSeen RecordAddress(ulong steamId, string addressHash)
        {
            var p = GetOrAdd(steamId);
            int i = p.AddressHashes.IndexOf(addressHash);
            if (i >= 0)
            {
                p.AddressHashes.RemoveAt(i);
                p.AddressHashes.Add(addressHash);
                return AddressSeen.Known;
            }
            p.AddressHashes.Add(addressHash);
            while (p.AddressHashes.Count > KnownPlayer.MaxAddresses) p.AddressHashes.RemoveAt(0);
            return p.AddressHashes.Count == 1 ? AddressSeen.FirstTime : AddressSeen.NewAddress;
        }
    }
}
