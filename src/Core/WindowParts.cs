using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Verboten.Core
{
    public static class WindowParts
    {
        public const int MaxBytes = 1380;

        public const char VerticalTab = (char)0x0B, LineSeparator = (char)0x2028;

        private static readonly HashSet<string> Paired = new HashSet<string>
        {
            "b", "i", "u", "s", "color", "size", "align", "indent", "line-indent", "line-height", "mspace", "cspace",
            "mark", "voffset", "font", "nobr", "margin", "width",
        };

        private static readonly Regex Tag = new Regex(
            @"\G<(?:#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3,4})|(/?)([A-Za-z][A-Za-z-]*)(=[^<>]*)?)>",
            RegexOptions.CultureInvariant);

        public static int Bytes(string text) => string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

        private enum Kind { Text, Open, Close }

        private const int Section = 3, Line = 2, Word = 1, Anywhere = 0;

        private struct Unit
        {
            public int Start, Length, Bytes;
            public Kind Kind;
            public string Name;
            public int Break;
        }

        public static List<string> Split(string text, int maxBytes = MaxBytes)
        {
            var parts = new List<string>();
            if (Bytes(text) <= maxBytes)
            {
                parts.Add(text ?? "");
                return parts;
            }

            var units = Units(text);
            int n = units.Count;
            var before = new int[n + 1];
            int lastVisible = -1;
            for (int k = 0; k < n; k++)
            {
                before[k + 1] = before[k] + units[k].Bytes;
                if (Visible(units[k])) lastVisible = k;
            }
            if (lastVisible < 0)
            {
                parts.Add(text);
                return parts;
            }

            var open = new List<(string Name, string Tag)>();
            int u = 0;
            while (u <= lastVisible)
            {
                var sb = new StringBuilder();
                foreach (var t in open) sb.Append(t.Tag);
                string prefix = sb.ToString();
                int prefixBytes = Bytes(prefix);
                if (prefixBytes + before[n] - before[u] <= maxBytes)
                {
                    parts.Add(prefix + text.Substring(units[u].Start));
                    break;
                }

                var furthest = new[] { -1, -1, -1, -1 };
                var even = new[] { -1, -1, -1, -1 };
                var evenSize = new[] { int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue };
                var stack = new List<(string Name, string Tag)>(open);
                int stackBytes = prefixBytes, firstVisible = -1;
                for (int v = u; v < n; v++)
                {
                    if (firstVisible >= 0)
                    {
                        furthest[Anywhere] = v;
                        int kind = units[v].Kind == Kind.Text ? units[v].Break : Anywhere;
                        if (kind != Anywhere)
                        {
                            furthest[kind] = v;
                            int rest = stackBytes + before[n] - before[v];
                            int larger = Math.Max(prefixBytes + before[v] - before[u], rest);
                            if (rest <= maxBytes && larger < evenSize[kind])
                            {
                                even[kind] = v;
                                evenSize[kind] = larger;
                            }
                        }
                    }
                    if (prefixBytes + before[v + 1] - before[u] > maxBytes) break;
                    stackBytes += Apply(stack, units[v], text);
                    if (firstVisible < 0 && Visible(units[v])) firstVisible = v;
                }

                int end = -1, cutKind = Anywhere;
                for (int k = Section; k >= Word && end < 0; k--)
                    if (even[k] >= 0) { end = even[k]; cutKind = k; }
                for (int k = Section; k >= Anywhere && end < 0; k--)
                    if (furthest[k] >= 0) { end = furthest[k]; cutKind = k; }
                if (end < 0)
                {
                    end = u;
                    while (!Visible(units[end])) end++;
                    end++;
                }

                int last = end;
                while (last > u + 1 && IsSeparator(units[last - 1], cutKind)) last--;
                int next = end;
                while (next < n && IsSeparator(units[next], cutKind)) next++;

                parts.Add(prefix + text.Substring(units[u].Start, units[last - 1].Start + units[last - 1].Length - units[u].Start));
                for (int w = u; w < next; w++) Apply(open, units[w], text);
                u = next;
            }
            return parts;
        }

        private static bool Visible(Unit unit) => unit.Kind == Kind.Text && unit.Break == Anywhere;

        private static bool IsSeparator(Unit unit, int cutKind) =>
            unit.Kind == Kind.Text && (cutKind >= Line ? unit.Break >= Line : cutKind == Word && unit.Break == Word);

        private static int Apply(List<(string Name, string Tag)> open, Unit unit, string text)
        {
            if (unit.Kind == Kind.Open)
            {
                open.Add((unit.Name, text.Substring(unit.Start, unit.Length)));
                return unit.Bytes;
            }
            if (unit.Kind == Kind.Close)
                for (int k = open.Count - 1; k >= 0; k--)
                    if (open[k].Name == unit.Name)
                    {
                        int bytes = Bytes(open[k].Tag);
                        open.RemoveAt(k);
                        return -bytes;
                    }
            return 0;
        }

        private static List<Unit> Units(string text)
        {
            var units = new List<Unit>();
            for (int i = 0; i < text.Length;)
            {
                if (text[i] == '<')
                {
                    var m = Tag.Match(text, i);
                    if (m.Success)
                    {
                        string name = m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant() : "color";
                        bool close = m.Groups[1].Value == "/";
                        if (Paired.Contains(name) && !(close && m.Groups[3].Success))
                        {
                            units.Add(new Unit
                            {
                                Start = i, Length = m.Length, Bytes = Bytes(m.Value), Kind = close ? Kind.Close : Kind.Open,
                                Name = name,
                            });
                            i += m.Length;
                            continue;
                        }
                    }
                }
                char c = text[i];
                bool pair = char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
                units.Add(new Unit
                {
                    Start = i, Length = pair ? 2 : 1,
                    Bytes = pair ? 4 : c < 0x80 ? 1 : c < 0x800 ? 2 : 3,
                    Kind = Kind.Text,
                    Break = c == '\n' ? Section : c == VerticalTab || c == LineSeparator ? Line : c == ' ' ? Word : Anywhere,
                });
                i += pair ? 2 : 1;
            }
            return units;
        }
    }
}
