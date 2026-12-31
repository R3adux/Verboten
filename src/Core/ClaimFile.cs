using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace Verboten.Core
{
    public sealed class RobotOwner
    {
        [XmlAttribute] public long RobotId;
        [XmlAttribute] public ulong SteamId;
    }

    public sealed class WaitingAnchor
    {
        [XmlAttribute] public long AnchorId;
        [XmlAttribute] public ulong Player;
    }

    [XmlRoot("Verboten")]
    public sealed class ClaimFile
    {
        public const int CurrentFormat = 1;

        [XmlAttribute] public int Format = CurrentFormat;
        [XmlAttribute] public long ServerMinutes;
        [XmlAttribute] public bool BuildersKnown;
        [XmlAttribute] public bool SharedKnown;
        [XmlElement("Claim")] public List<Claim> Claims = new List<Claim>();
        [XmlElement("Friendship")] public List<Friendship> Friendships = new List<Friendship>();
        [XmlElement("Guest")] public List<GuestEntry> Guests = new List<GuestEntry>();
        [XmlElement("Player")] public List<KnownPlayer> Players = new List<KnownPlayer>();
        [XmlElement("Robot")] public List<RobotOwner> Robots = new List<RobotOwner>();
        [XmlElement("Waiting")] public List<WaitingAnchor> Waiting = new List<WaitingAnchor>();

        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(ClaimFile));

        public static void Write(Stream stream, ClaimFile file)
        {
            Sanitize(file);
            Serializer.Serialize(stream, file);
        }

        public static void Write(Stream stream, IEnumerable<Claim> claims, IEnumerable<KnownPlayer> players = null)
        {
            Write(stream, new ClaimFile
            {
                Claims = new List<Claim>(claims),
                Players = players != null ? new List<KnownPlayer>(players) : new List<KnownPlayer>(),
            });
        }

        public static ClaimFile Read(Stream stream)
        {
            ClaimFile file;
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { CheckCharacters = false, CloseInput = false }))
                file = (ClaimFile)Serializer.Deserialize(reader) ?? new ClaimFile();
            if (file.Claims == null) file.Claims = new List<Claim>();
            if (file.Friendships == null) file.Friendships = new List<Friendship>();
            if (file.Guests == null) file.Guests = new List<GuestEntry>();
            if (file.Players == null) file.Players = new List<KnownPlayer>();
            if (file.Robots == null) file.Robots = new List<RobotOwner>();
            if (file.Waiting == null) file.Waiting = new List<WaitingAnchor>();
            return file;
        }

        private static void Sanitize(ClaimFile file)
        {
            if (file.Claims != null)
                foreach (var c in file.Claims)
                {
                    if (c == null) continue;
                    c.Name = XmlSafe(c.Name);
                    c.OwnerName = XmlSafe(c.OwnerName);
                    if (c.Members != null) foreach (var m in c.Members) if (m != null) m.Name = XmlSafe(m.Name);
                    if (c.Incidents != null) foreach (var i in c.Incidents) if (i != null) i.Text = XmlSafe(i.Text);
                }
            if (file.Players != null)
                foreach (var p in file.Players)
                {
                    if (p == null) continue;
                    p.Name = XmlSafe(p.Name);
                    if (p.Notices != null)
                        for (int n = 0; n < p.Notices.Count; n++) p.Notices[n] = XmlSafe(p.Notices[n]);
                }
        }

        public static string XmlSafe(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            StringBuilder sb = null;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                bool ok = pair || XmlConvert.IsXmlChar(c);
                if (!ok && sb == null) sb = new StringBuilder(text, 0, i, text.Length);
                if (ok && sb != null)
                {
                    sb.Append(c);
                    if (pair) sb.Append(text[i + 1]);
                }
                if (pair) i++;
            }
            return sb?.ToString() ?? text;
        }
    }
}
