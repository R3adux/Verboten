using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class LangTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Verboten.csproj"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return dir.FullName;
        }

        internal static Dictionary<string, string> Load(string code) =>
            LangTable.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Lang", code + ".txt")));

        [Fact]
        public void Parse_BlocksCommentsAndIndentation()
        {
            var t = LangTable.Parse("# comment\n[a]\nOne line\n\n[b.c]\n  indented\nsecond\n\n\n[d-e]\n x {name} y\n");
            Assert.Equal("One line", t["a"]);
            Assert.Equal("  indented\nsecond", t["b.c"]);
            Assert.Equal(" x {name} y", t["d-e"]);
            Assert.Equal(" x Bob y", LangTable.Format(t["d-e"], ("name", "Bob")));
            Assert.Equal("{unknown} stays", LangTable.Format("{unknown} stays", ("name", "Bob")));
        }

        [Fact]
        public void German_HasExactlyTheEnglishKeys_WithTheSamePlaceholders()
        {
            var en = Load("en");
            var de = Load("de");
            Assert.Empty(en.Keys.Except(de.Keys));
            Assert.Empty(de.Keys.Except(en.Keys));
            foreach (var key in en.Keys)
                Assert.True(LangTable.PlaceholdersOf(en[key]).SetEquals(LangTable.PlaceholdersOf(de[key])),
                    $"[{key}] uses other placeholders in German: {string.Join(",", LangTable.PlaceholdersOf(de[key]))}");
            foreach (var kv in de) Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"[{kv.Key}] is empty in German");
        }

        [Fact]
        public void EveryTextTheCodeAsksFor_Exists()
        {
            var en = Load("en");
            var missing = UsedKeys().Where(k => !en.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0, "Missing texts: " + string.Join(", ", missing));
        }

        [Fact]
        public void EveryText_IsUsedByTheCode()
        {
            var used = UsedKeys(anyLiteral: true);
            var unused = Load("en").Keys.Where(k => !used.Contains(k)).ToList();
            Assert.True(unused.Count == 0, "Texts nothing asks for: " + string.Join(", ", unused));
        }

        [Fact]
        public void EveryCall_GivesExactlyTheValuesItsTextNeeds()
        {
            var en = Load("en");
            var wrong = new List<string>();
            int calls = 0;
            foreach (var file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(code, "\\b(?:T|Remark)\\((?=[^)]*\")"))
                {
                    var args = Arguments(code, m.Index + m.Length);
                    var values = args.Skip(1).Select(a => Regex.Match(a, "^\\(\"(\\w+)\"")).ToList();
                    if (args[0].Contains("+") || values.Any(v => !v.Success)) continue;
                    foreach (Match key in Regex.Matches(args[0], "\"([a-z0-9_.\\-]+)\""))
                    {
                        if (!en.TryGetValue(key.Groups[1].Value, out string text)) continue;
                        calls++;
                        if (!LangTable.PlaceholdersOf(text).SetEquals(values.Select(v => v.Groups[1].Value)))
                            wrong.Add($"[{key.Groups[1].Value}] in {Path.GetFileName(file)}");
                    }
                }
            }
            Assert.True(calls > 100, $"Only {calls} calls found");
            Assert.True(wrong.Count == 0, "Values and placeholders differ: " + string.Join(", ", wrong));
        }

        private static List<string> Arguments(string code, int start)
        {
            var args = new List<string>();
            int depth = 0;
            bool quoted = false;
            for (int i = start, from = start; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '"' && code[i - 1] != '\\') quoted = !quoted;
                if (quoted) continue;
                if ((c == ',' || c == ')') && depth == 0)
                {
                    args.Add(code.Substring(from, i - from).Trim());
                    from = i + 1;
                    if (c == ')') break;
                }
                else if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
            }
            return args;
        }

        private static SortedSet<string> UsedKeys(bool anyLiteral = false)
        {
            var used = new SortedSet<string>();
            string pattern = anyLiteral ? "\"([a-z0-9_.\\-]+)\"" : "\\bT\\(\"([a-z0-9_.\\-]+)\"";
            foreach (var file in Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), pattern))
                    if (!m.Groups[1].Value.EndsWith(".")) used.Add(m.Groups[1].Value);
            foreach (var d in new[] { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" }) used.Add("dir." + d);
            foreach (var r in new[] { "owner", "friend", "builder", "guest", "none" }) { used.Add("role." + r); used.Add("role_short." + r); }
            foreach (var w in new[] { "attack", "drop", "build", "take", "dig", "use", "other", "link", "land", "hazard" }) { used.Add("denied." + w); used.Add("incident." + w); }
            used.Add("denied.delivery");
            foreach (var u in new[] { "friend", "guest", "remove", "owner", "pin" }) used.Add("usage." + u);
            foreach (var k in new[] { "problem.landing", "problem.gap" }) used.Add(k);
            return used;
        }

        [Theory]
        [InlineData("en")]
        [InlineData("de")]
        public void SecondHelpPage_FitsOneWindow_ForAdminsToo(string code)
        {
            var texts = Load(code);
            string page = "<size=90%><align=left><align=center><size=115%><b><#F54>" + texts["help.window_title"] + "</color></b></size></align>\n";
            foreach (var heading in new[] { "help.h_roles", "help.h_size", "help.h_expiry", "help.h_more" }) page += "<#FA2><b>" + texts[heading] + "</b></color>\n";
            foreach (var body in new[] { "help.roles", "help.size", "help.expiry", "help.more", "help.admin" }) page += texts[body] + "\n";
            page += "<align=center><i><#FA2>" + texts["help.slogan"] + "</color></i></align></align></size>";
            page = LangTable.Format(page, ("anchor", "autolathe"), ("max", "50 x 50 m"), ("count", 3), ("landing", 40), ("gap", 10), ("days", 7));
            page = Regex.Replace(page, "/claim [a-z]+(?: <[^<>]+>)?", m => "<#7DF>" + m.Value + "</color>");
            Assert.True(WindowParts.Bytes(page) <= WindowParts.MaxBytes, $"{WindowParts.Bytes(page)} bytes");
        }

        [Fact]
        public void CompassCodes_MatchTheTexts()
        {
            var en = Load("en");
            foreach (var (dx, dz) in new[] { (0f, -1f), (-1f, -1f), (-1f, 0f), (-1f, 1f), (0f, 1f), (1f, 1f), (1f, 0f), (1f, -1f) })
                Assert.True(en.ContainsKey("dir." + ClaimGeometry.Compass(dx, dz)));
        }
    }
}
