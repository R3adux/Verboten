using System;
using System.Collections.Generic;
using System.Text;

namespace Verboten.Core
{
    public static class NameSearch
    {
        private const int Beginning = 1, Part = 2, Typo = 3, Nothing = int.MaxValue;
        private const int LettersForBeginning = 2, LettersForPart = 3, LettersForTypo = 4, LettersForTwoTypos = 7;

        public static List<ulong> Exact(string text, IEnumerable<(ulong Id, string Name, bool Online)> people)
        {
            var found = new List<ulong>();
            string wanted = text?.Trim();
            foreach (var p in people)
                if ((string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase) || p.Id.ToString() == wanted) && !found.Contains(p.Id))
                    found.Add(p.Id);
            return found;
        }

        public static List<ulong> Similar(string text, IEnumerable<(ulong Id, string Name, bool Online)> people)
        {
            string wanted = Letters(text);
            int bestOnline = Nothing, bestOffline = Nothing;
            var online = new List<ulong>();
            var offline = new List<ulong>();
            foreach (var p in people)
            {
                int rank = Rank(wanted, Letters(p.Name), p.Online);
                if (p.Online) Keep(p.Id, rank, online, ref bestOnline);
                else Keep(p.Id, rank, offline, ref bestOffline);
            }
            if (bestOffline >= bestOnline) return online;
            foreach (var id in offline)
                if (!online.Contains(id)) online.Add(id);
            return online;
        }

        private static void Keep(ulong id, int rank, List<ulong> found, ref int best)
        {
            if (rank == Nothing || rank > best) return;
            if (rank < best) found.Clear();
            best = rank;
            if (!found.Contains(id)) found.Add(id);
        }

        private static int Rank(string wanted, string name, bool typos)
        {
            if (wanted.Length == 0 || name.Length == 0) return Nothing;
            if (name == wanted) return 0;
            if (wanted.Length >= LettersForBeginning && name.StartsWith(wanted, StringComparison.Ordinal)) return Beginning;
            if (wanted.Length >= LettersForPart && name.IndexOf(wanted, StringComparison.Ordinal) >= 0) return Part;
            if (!typos || wanted.Length < LettersForTypo) return Nothing;
            int errors = Errors(wanted, name);
            return errors <= (wanted.Length < LettersForTwoTypos ? 1 : 2) ? Typo + errors : Nothing;
        }

        private static int Errors(string wanted, string name)
        {
            var beforeLast = new int[name.Length + 1];
            var last = new int[name.Length + 1];
            for (int i = 1; i <= wanted.Length; i++)
            {
                var row = new int[name.Length + 1];
                row[0] = i;
                for (int j = 1; j <= name.Length; j++)
                {
                    int replaced = last[j - 1] + (wanted[i - 1] == name[j - 1] ? 0 : 1);
                    row[j] = Math.Min(replaced, Math.Min(last[j], row[j - 1]) + 1);
                    if (i > 1 && j > 1 && wanted[i - 1] == name[j - 2] && wanted[i - 2] == name[j - 1])
                        row[j] = Math.Min(row[j], beforeLast[j - 2] + 1);
                }
                beforeLast = last;
                last = row;
            }
            int best = wanted.Length;
            foreach (int errors in last) best = Math.Min(best, errors);
            return best;
        }

        public static string Letters(string text)
        {
            var letters = new StringBuilder();
            foreach (char c in Decomposed(text ?? ""))
                if (char.IsLetterOrDigit(c)) letters.Append(char.ToLowerInvariant(c));
            return letters.ToString();
        }

        private static string Decomposed(string text)
        {
            try { return text.Normalize(NormalizationForm.FormKD); }
            catch { return text; }
        }
    }
}
