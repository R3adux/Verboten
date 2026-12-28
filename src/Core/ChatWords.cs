using System;
using System.Collections.Generic;

namespace Verboten.Core
{
    public static class ChatWords
    {
        public const string Command = "claim";

        private static readonly HashSet<string> ShortForms = new HashSet<string> { "help", "friend", "guest", "add", "remove", "yes" };
        private static readonly HashSet<string> Fillers = new HashSet<string> { "as", "a", "an", "als", "ein" };

        public static string[] ArgsOf(string text)
        {
            var words = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || (words[0][0] != '/' && words[0][0] != '!')) return null;
            string first = words[0].Substring(1).ToLowerInvariant();
            if (first == Command)
            {
                var args = new string[words.Length - 1];
                Array.Copy(words, 1, args, 0, args.Length);
                return args;
            }
            if (words[0][0] != '/' || !ShortForms.Contains(first)) return null;
            words[0] = first;
            return words;
        }

        public static Role WhoAsWhat(string verb, string rest, out string name)
        {
            var words = new List<string>(rest.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (Roles.TryParse(verb, out var role))
            {
                if (words.Count > 1 && words[0].Equals("add", StringComparison.OrdinalIgnoreCase)) words.RemoveAt(0);
            }
            else if (words.Count > 0 && Roles.TryParse(words[words.Count - 1], out role))
            {
                words.RemoveAt(words.Count - 1);
                while (words.Count > 1 && Fillers.Contains(words[words.Count - 1].ToLowerInvariant())) words.RemoveAt(words.Count - 1);
            }
            else if (words.Count > 1 && Roles.TryParse(words[0], out role)) words.RemoveAt(0);
            else role = Role.None;
            name = string.Join(" ", words);
            return role;
        }
    }
}
