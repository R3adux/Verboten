using System.Collections.Generic;
using System.Linq;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class NameSearchTests
    {
        private static readonly string[] Online = { "Captain Nova", "novastar", "Iron-Wolf_77", "Jürgen", "★ Zoë ★", "Ｆａｎｃｙ", "Вика", "X" };
        private static readonly string[] Offline = { "Nova Prime", "Ironwood", "Quentin", "Zoe" };

        private static List<(ulong, string, bool)> People() =>
            Online.Select((name, i) => ((ulong)i + 1, name, true)).Concat(Offline.Select((name, i) => ((ulong)i + 101, name, false))).ToList();

        private static string NameOf(ulong id) => id > 100 ? Offline[id - 101] : Online[id - 1];

        private static string Names(IEnumerable<ulong> ids) => string.Join("|", ids.Select(NameOf));

        [Theory]
        [InlineData("captain", "Captain Nova")]
        [InlineData("CAPTAINNOVA", "Captain Nova")]
        [InlineData("<Captain Nova>", "Captain Nova")]
        [InlineData("iron wolf", "Iron-Wolf_77")]
        [InlineData("wolf", "Iron-Wolf_77")]
        [InlineData("jurgen", "Jürgen")]
        [InlineData("Jü", "Jürgen")]
        [InlineData("fancy", "Ｆａｎｃｙ")]
        [InlineData("вик", "Вика")]
        [InlineData("x", "X")]
        public void APieceOfTheName_IsEnough(string text, string name) => Assert.Equal(name, Names(NameSearch.Similar(text, People())));

        [Theory]
        [InlineData("captian", "Captain Nova")]
        [InlineData("novstar", "novastar")]
        [InlineData("jrugen", "Jürgen")]
        [InlineData("ironwlf77", "Iron-Wolf_77")]
        public void SmallTypos_AreForgiven(string text, string name) => Assert.Equal(name, Names(NameSearch.Similar(text, People())));

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("???")]
        [InlineData("n")]
        [InlineData("va")]
        [InlineData("nobody")]
        [InlineData("quantin")]
        public void NoGuessing(string text) => Assert.Empty(NameSearch.Similar(text, People()));

        [Theory]
        [InlineData("nov", "novastar")]
        [InlineData("ova", "Captain Nova|novastar")]
        [InlineData("iron", "Iron-Wolf_77")]
        [InlineData("prime", "Nova Prime")]
        [InlineData("ironwood", "Iron-Wolf_77|Ironwood")]
        [InlineData("zoe", "★ Zoë ★")]
        public void WhoIsHere_ComesFirst(string text, string names) => Assert.Equal(names, Names(NameSearch.Similar(text, People())));

        [Fact]
        public void ABetterHitOffline_IsShownNextToTheOneOnline()
        {
            var people = new List<(ulong, string, bool)> { (1, "Bobby", true), (2, "Bob", false) };
            Assert.Equal(new ulong[] { 1, 2 }, NameSearch.Similar("bob", people));
            Assert.Equal(new ulong[] { 1 }, NameSearch.Similar("bobb", people));
        }

        [Fact]
        public void Exact_ByFullNameOrSteamId_EveryoneWithThatName()
        {
            var people = new List<(ulong, string, bool)>
            {
                (76561198000000001UL, "Bob", true), (76561198000000001UL, "Bob", true), (76561198000000002UL, "bob", false), (76561198000000003UL, "Bobby", true),
            };
            Assert.Equal(new[] { 76561198000000001UL, 76561198000000002UL }, NameSearch.Exact(" BOB ", people));
            Assert.Equal(new[] { 76561198000000003UL }, NameSearch.Exact("76561198000000003", people));
            Assert.Empty(NameSearch.Exact("Bo", people));
            Assert.Empty(NameSearch.Exact("", people));
            Assert.Empty(NameSearch.Exact(null, people));
        }

        [Fact]
        public void SamePersonUnderTwoNames_CountsOnce()
        {
            var people = new List<(ulong, string, bool)> { (1, "Rion", true), (1, "Rion the Great", true) };
            Assert.Equal(new ulong[] { 1 }, NameSearch.Similar("rio", people));
        }

        [Theory]
        [InlineData("Jürgen Groß", "jurgengroß")]
        [InlineData("S y s t e m!", "system")]
        [InlineData("\uD800x", "x")]
        [InlineData("★★★", "")]
        [InlineData(null, "")]
        public void Letters(string text, string letters) => Assert.Equal(letters, NameSearch.Letters(text));
    }
}
