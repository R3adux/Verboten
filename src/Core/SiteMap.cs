using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Verboten.Core
{
    public static class SiteMap
    {
        public const int Size = 25;
        public const int Half = Size / 2;

        public const int MinSize = 11;

        public const string Yours = "#6C6", Friend = "#EC4", White = "#FFF", Other = "#F55";

        private const float CellWidth = 0.75f, LineHeight = 0.19f;
        private const float Indent = 9.5f;

        public const float Cell = 2f;

        public enum What { Nothing, Claim, Building, Player, You }

        public enum Whose { Yours, Guest, Friend, Other }

        public struct Mark
        {
            public What What;
            public Whose Whose;

            public Mark(What what, Whose whose) { What = what; Whose = whose; }
        }

        public static int CellOf(float v) => (int)Math.Floor(v / Cell);

        private static float Middle(int i) => (i + 0.5f) * Cell;

        public static void Area(float x, float z, out float minX, out float maxX, out float minZ, out float maxZ)
        {
            int ci = CellOf(x), cj = CellOf(z);
            minX = (ci - Half) * Cell;
            maxX = (ci + Half + 1) * Cell;
            minZ = (cj - Half) * Cell;
            maxZ = (cj + Half + 1) * Cell;
        }

        public static Mark[,] Build(ulong me, float x, float z, IEnumerable<Claim> claims, Friendships friends,
            IEnumerable<(float X, float Z, ulong Owner)> buildings, IEnumerable<(float X, float Z, ulong Id)> players)
        {
            friends = friends ?? Friendships.None;
            var all = new List<Claim>();
            if (claims != null)
                foreach (var c in claims)
                    if (c != null) all.Add(c);
            var guests = new HashSet<ulong>(friends.GuestsOf(me));
            var partners = new HashSet<ulong>();
            foreach (var c in all)
            {
                if (c.OwnerId == me) guests.UnionWith(c.GuestIds());
                if (c.OwnerId != me && c.RoleOf(me) != Role.Builder) continue;
                partners.Add(c.OwnerId);
                partners.UnionWith(c.Builders);
            }

            var map = new Mark[Size, Size];
            int ci = CellOf(x), cj = CellOf(z);

            void Put(int i, int j, What what, Whose whose)
            {
                int row = j - (cj - Half);
                int col = (ci + Half) - i;
                if (row < 0 || row >= Size || col < 0 || col >= Size) return;
                var old = map[row, col];
                if (what > old.What || (what == old.What && whose > old.Whose)) map[row, col] = new Mark(what, whose);
            }

            Whose Of(ulong id, bool player) =>
                id == me ? Whose.Yours
                : friends.Are(me, id) || (player && partners.Contains(id)) ? Whose.Friend
                : player && guests.Contains(id) ? Whose.Guest
                : Whose.Other;

            foreach (var c in all)
            {
                var whose = c.RoleOf(me) == Role.Builder ? Whose.Friend : Of(c.OwnerId, false);
                for (int i = ci - Half; i <= ci + Half; i++)
                    for (int j = cj - Half; j <= cj + Half; j++)
                        if (c.Contains(Middle(i), Middle(j))) Put(i, j, What.Claim, whose);
            }
            if (buildings != null)
                foreach (var b in buildings)
                {
                    var whose = Of(b.Owner, false);
                    if (whose == Whose.Other && all.Exists(c => !c.IsServerOwned && c.Contains(b.X, b.Z) && c.IsOurs(me) && c.IsOurs(b.Owner))) whose = Whose.Friend;
                    Put(CellOf(b.X), CellOf(b.Z), What.Building, whose);
                }
            if (players != null)
                foreach (var p in players)
                    if (p.Id != me) Put(CellOf(p.X), CellOf(p.Z), What.Player, Of(p.Id, true));
            Put(ci, cj, What.You, Whose.Yours);
            return map;
        }

        public static Mark[,] Crop(Mark[,] map)
        {
            int n = map.GetLength(0);
            if (n <= MinSize) return map;
            var inner = new Mark[n - 2, n - 2];
            for (int row = 0; row < n - 2; row++)
                for (int col = 0; col < n - 2; col++)
                    inner[row, col] = map[row + 1, col + 1];
            return inner;
        }

        public static Mark[,] Fit(Mark[,] map, Func<Mark[,], string> window, int maxBytes)
        {
            while (map.GetLength(0) > MinSize && WindowParts.Bytes(window(map)) > maxBytes) map = Crop(map);
            return map;
        }

        public static string Text(Mark[,] map)
        {
            int n = map.GetLength(0), half = n / 2;
            int margin = half;
            for (int row = 0; row < n && margin > 0; row++)
                for (int col = 0; col < margin; col++)
                    if (map[row, col].What != What.Nothing) { margin = col; break; }

            var sb = new StringBuilder();
            sb.Append("<mspace=").Append(Em(CellWidth)).Append("><line-height=").Append(Em(LineHeight))
              .Append("><indent=").Append(Em(Indent + CellWidth * ((Size - n) / 2 + margin))).Append('>');
            sb.Append(' ', half - margin).Append("<b>N</b>");
            string open = null;
            for (int row = 0; row < n; row++)
            {
                sb.Append('\n');
                int end = n;
                while (end > margin && map[row, end - 1].What == What.Nothing) end--;
                for (int col = margin; col < end; col++)
                {
                    var m = map[row, col];
                    if (m.What == What.Nothing) { sb.Append(' '); continue; }
                    string colour = Colour(m);
                    if (colour != open)
                    {
                        sb.Append('<').Append(colour).Append('>');
                        open = colour;
                    }
                    sb.Append(Symbol(m.What));
                }
            }
            sb.Append("</indent></line-height></mspace>");
            return sb.ToString();
        }

        private static string Em(float v) => v.ToString("0.##", CultureInfo.InvariantCulture) + "em";

        private static string Colour(Mark m)
        {
            if (m.What == What.You) return White;
            switch (m.Whose)
            {
                case Whose.Yours: return Yours;
                case Whose.Guest: return White;
                case Whose.Friend: return Friend;
                default: return Other;
            }
        }

        private static char Symbol(What what)
        {
            switch (what)
            {
                case What.Claim: return '.';
                case What.Building: return '#';
                case What.Player: return '\u2022';
                case What.You: return 'X';
                default: return ' ';
            }
        }
    }
}
