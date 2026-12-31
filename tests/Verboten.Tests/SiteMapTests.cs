using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Verboten.Core;
using Xunit;
using static Verboten.Core.SiteMap;

namespace Verboten.Tests
{
    public class SiteMapTests
    {
        private const ulong Me = Make.Owner, Fred = Make.Friend, Gina = Make.Guest, Stan = Make.Stranger;
        private static readonly Friendships Friends = Friendships.None.With(Me, Fred);
        private const int Mid = Half;

        private static Mark[,] Around(float x, float z, IEnumerable<Claim> claims = null,
            IEnumerable<(float, float, ulong)> buildings = null, IEnumerable<(float, float, ulong)> players = null) =>
            Build(Me, x, z, claims, Friends, buildings, players);

        private static int Count(Mark[,] map, What what)
        {
            int n = 0;
            foreach (var m in map) if (m.What == what) n++;
            return n;
        }

        private static Claim Mine(float x, float z, float reach, params ulong[] guests)
        {
            var c = Make.Claim(x, z, reach, Me);
            foreach (var g in guests) c.Members.Add(new ClaimMember { SteamId = g, Role = Role.Guest, Name = "Gast" });
            return c;
        }

        private static Claim Box(float minX, float maxX, float minZ, float maxZ, ulong owner)
        {
            var c = Make.Claim((minX + maxX) / 2, (minZ + maxZ) / 2, 1f, owner);
            c.MinX = minX; c.MaxX = maxX; c.MinZ = minZ; c.MaxZ = maxZ;
            return c;
        }

        [Fact]
        public void Cells_AreOneFrame_FromOneEvenMeterToTheNext()
        {
            Assert.Equal(2f, Cell);
            Assert.Equal(0, CellOf(0f));
            Assert.Equal(0, CellOf(1.99f));
            Assert.Equal(1, CellOf(2f));
            Assert.Equal(-1, CellOf(-0.01f));
            Assert.Equal(-121, CellOf(-241f));
        }

        [Fact]
        public void Map_Is25By25Cells_50m_YouInTheMiddle_OnlyOnce()
        {
            var map = Around(101f, -37f, players: new[] { (101f, -27f, Me) });
            Assert.Equal(25, map.GetLength(0));
            Assert.Equal(25, map.GetLength(1));
            Assert.Equal(new Mark(What.You, Whose.Yours), map[Mid, Mid]);
            Assert.Equal(1, Count(map, What.You));
            Assert.Equal(0, Count(map, What.Player));
            Area(101f, -37f, out float minX, out float maxX, out float minZ, out float maxZ);
            Assert.Equal((76f, 126f, -62f, -12f), (minX, maxX, minZ, maxZ));
        }

        [Fact]
        public void NorthIsUp_EastIsRight_LikeTheCompass()
        {
            var map = Around(1f, 1f, buildings: new[] { (1f, -5f, Me), (-5f, 1f, Me) });
            Assert.Equal(What.Building, map[Mid - 3, Mid].What);
            Assert.Equal(What.Building, map[Mid, Mid + 3].What);
            Assert.Equal(What.Nothing, map[Mid + 3, Mid].What);
            Assert.Equal(What.Nothing, map[Mid, Mid - 3].What);
        }

        [Fact]
        public void Colours_SeenFromThePlayer_GuestsOnlyAsPlayers()
        {
            var claims = new[] { Mine(1000f, 1000f, 5f, Gina) };
            var map = Around(1f, 1f, claims,
                buildings: new[] { (5f, 1f, Me), (7f, 1f, Fred), (9f, 1f, Gina), (11f, 1f, Stan) },
                players: new[] { (1f, 5f, Fred), (1f, 7f, Gina), (1f, 9f, Stan) });
            Assert.Equal(new Mark(What.Building, Whose.Yours), map[Mid, Mid - 2]);
            Assert.Equal(new Mark(What.Building, Whose.Friend), map[Mid, Mid - 3]);
            Assert.Equal(new Mark(What.Building, Whose.Other), map[Mid, Mid - 4]);
            Assert.Equal(new Mark(What.Building, Whose.Other), map[Mid, Mid - 5]);
            Assert.Equal(new Mark(What.Player, Whose.Friend), map[Mid + 2, Mid]);
            Assert.Equal(new Mark(What.Player, Whose.Guest), map[Mid + 3, Mid]);
            Assert.Equal(new Mark(What.Player, Whose.Other), map[Mid + 4, Mid]);
        }

        [Fact]
        public void Claims_Yours_YourFriends_AndOthers_AlsoWhereYouAreAGuest()
        {
            var stans = Make.Claim(1f, 15f, 5f, Stan);
            stans.Members.Add(new ClaimMember { SteamId = Me, Role = Role.Guest, Name = "Bob" });
            var map = Around(1f, 1f, new[] { Mine(-10f, 1f, 5f), Make.Claim(15f, 1f, 5f, Fred), stans });
            Assert.Equal(new Mark(What.Claim, Whose.Yours), map[Mid, Mid + 5]);
            Assert.Equal(new Mark(What.Claim, Whose.Friend), map[Mid, Mid - 7]);
            Assert.Equal(new Mark(What.Claim, Whose.Other), map[Mid + 7, Mid]);
        }

        [Fact]
        public void BasesBuiltTogether_LookLikeFriends_ForEveryoneInvolved()
        {
            var shared = Make.Claim(1f, 1f, 10f, Stan);
            shared.Builders.AddRange(new[] { Me, Gina });
            var map = Around(1f, 1f, new[] { shared },
                buildings: new[] { (5f, 1f, Stan), (7f, 1f, Gina), (15f, 1f, Gina), (5f, 5f, 7UL) },
                players: new[] { (1f, 5f, Stan), (1f, 15f, Gina), (1f, 19f, 7UL) });
            Assert.Equal(new Mark(What.Claim, Whose.Friend), map[Mid - 3, Mid]);
            Assert.Equal(new Mark(What.Building, Whose.Friend), map[Mid, Mid - 2]);
            Assert.Equal(new Mark(What.Building, Whose.Friend), map[Mid, Mid - 3]);
            Assert.Equal(new Mark(What.Building, Whose.Other), map[Mid, Mid - 7]);
            Assert.Equal(new Mark(What.Building, Whose.Other), map[Mid + 2, Mid - 2]);
            Assert.Equal(new Mark(What.Player, Whose.Friend), map[Mid + 2, Mid]);
            Assert.Equal(new Mark(What.Player, Whose.Friend), map[Mid + 7, Mid]);
            Assert.Equal(new Mark(What.Player, Whose.Other), map[Mid + 9, Mid]);
        }

        [Fact]
        public void YourOwnBase_StaysYours_YourCoBuildersLookLikeFriends()
        {
            var mine = Mine(1f, 1f, 10f, Gina);
            mine.Builders.Add(Stan);
            var map = Around(1f, 1f, new[] { mine }, buildings: new[] { (5f, 1f, Stan) }, players: new[] { (1f, 5f, Stan), (1f, 7f, Gina) });
            Assert.Equal(new Mark(What.Claim, Whose.Yours), map[Mid - 3, Mid]);
            Assert.Equal(new Mark(What.Building, Whose.Friend), map[Mid, Mid - 2]);
            Assert.Equal(new Mark(What.Player, Whose.Friend), map[Mid + 2, Mid]);
            Assert.Equal(new Mark(What.Player, Whose.Guest), map[Mid + 3, Mid]);
        }

        [Fact]
        public void Claim_FillsTheCellsWhereAFrameWouldLieInIt()
        {
            Assert.Equal(25, Count(Around(1f, 21f, new[] { Make.Claim(5f, 5f, 5f, Stan) }), What.Claim));
            Assert.Equal(25, Count(Around(1f, 21f, new[] { Box(-0.5f, 10.5f, -0.5f, 10.5f, Stan) }), What.Claim));
            Assert.Equal(25, Count(Around(1f, 21f, new[] { Box(1f, 9f, 1f, 9f, Stan) }), What.Claim));
            Assert.Equal(9, Count(Around(1f, 21f, new[] { Box(1.001f, 8.999f, 1.001f, 8.999f, Stan) }), What.Claim));
        }

        [Fact]
        public void Claim_ShowsExactlyWhereItsOwnTestPutsAFrameInside()
        {
            var claim = Box(-7.3f, 12.6f, 3f, 20.5f, Stan);
            var map = Around(1f, 1f, new[] { claim });
            for (int row = 0; row < Size; row++)
                for (int col = 0; col < Size; col++)
                {
                    float x = 1f + (Mid - col) * Cell, z = 1f + (row - Mid) * Cell;
                    Assert.Equal(claim.Contains(x, z), map[row, col].What == What.Claim);
                }
            Assert.Equal(10 * 9, Count(map, What.Claim));
        }

        [Fact]
        public void LargestClaim_FillsTheMapFromItsMiddle_ElseTheEdgeCutsIt()
        {
            var claim = Mine(1f, 1f, 25f);
            Assert.Equal(Size * Size - 1, Count(Around(1f, 1f, new[] { claim }), What.Claim));
            Assert.Equal((Size - 1) * Size - 1, Count(Around(3f, 1f, new[] { claim }), What.Claim));
        }

        [Fact]
        public void SharedCell_YouBeforePlayersBeforeBuildingsBeforeClaims_ForeignBeforeYours()
        {
            var claims = new[] { Mine(5f, 1f, 3f) };
            var mine = (2.5f, 1f, Me);
            var stans = (3.5f, 1.5f, Stan);
            Assert.Equal(new Mark(What.Claim, Whose.Yours), Around(1f, 1f, claims)[Mid, Mid - 1]);
            Assert.Equal(new Mark(What.Building, Whose.Yours), Around(1f, 1f, claims, new[] { mine })[Mid, Mid - 1]);
            Assert.Equal(new Mark(What.Building, Whose.Other), Around(1f, 1f, claims, new[] { mine, stans })[Mid, Mid - 1]);
            Assert.Equal(new Mark(What.Player, Whose.Friend),
                Around(1f, 1f, claims, new[] { mine, stans }, new[] { (3f, 1f, Fred) })[Mid, Mid - 1]);
            Assert.Equal(new Mark(What.Player, Whose.Other),
                Around(1f, 1f, claims, new[] { mine, stans }, new[] { (3f, 1f, Fred), (3f, 0.5f, Stan) })[Mid, Mid - 1]);
            Assert.Equal(new Mark(What.You, Whose.Yours), Around(1f, 1f, players: new[] { (1f, 1f, Stan) })[Mid, Mid]);
        }

        [Fact]
        public void BeyondTheEdge_LeftOut()
        {
            var map = Around(1f, 1f, new[] { Make.Claim(500f, 500f, 20f, Stan) },
                new[] { (1000f, 1000f, Stan), (-24.5f, 1f, Me), (25.9f, 1f, Me), (1f, -23.9f, Me) },
                new[] { (1f, 26.1f, Fred), (26f, 1f, Fred) });
            Assert.Equal(1, Count(map, What.You));
            Assert.Equal(2, Count(map, What.Building));
            Assert.Equal(What.Building, map[Mid, 0].What);
            Assert.Equal(What.Building, map[0, Mid].What);
            Assert.Equal(0, Count(map, What.Claim) + Count(map, What.Player));
        }

        private static readonly string[] TwoBases =
        {
            "         yyyyyyyooooooooo",
            "         yyyyyyyooooooooo",
            "         yyYYYyyoooooOOoo",
            "         yyOYYOyOOOOOOOoo",
            "         yyOYyyyoooooOooo",
            "         yyyYyyyoooooOooo",
            "         y*yYyyyoooooOooo",
            "         yyyYyyyoooooOooo",
            "         yyyYyyyoooooOooo",
            "         yyyYyyyoooooOooo",
            "         yyyYyyyoooooOooo",
            "         OOOYYYYOOOOOOooo",
            "         yyyXYYYooooooooo",
            "         yyyYYYYooooooooo",
            "         yyyyyyy",
        };

        private static Mark[,] Scene(params string[] rows)
        {
            var map = new Mark[Size, Size];
            for (int row = 0; row < rows.Length; row++)
                for (int col = 0; col < rows[row].Length; col++)
                    map[row, col] = Letter(rows[row][col]);
            return map;
        }

        private static Mark Letter(char c)
        {
            switch (c)
            {
                case 'y': return new Mark(What.Claim, Whose.Yours);
                case 'Y': return new Mark(What.Building, Whose.Yours);
                case 'f': return new Mark(What.Claim, Whose.Friend);
                case 'F': return new Mark(What.Building, Whose.Friend);
                case 'o': return new Mark(What.Claim, Whose.Other);
                case 'O': return new Mark(What.Building, Whose.Other);
                case '*': return new Mark(What.Player, Whose.Guest);
                case 'X': return new Mark(What.You, Whose.Yours);
                default: return default;
            }
        }

        private static readonly Dictionary<string, string> English = LangTests.Load("en");

        private static string Page(Mark[,] map)
        {
            string T(string key, params (string, object)[] values) => LangTable.Format(English[key], values);
            string Heading(string key) => "<#FA2><b>" + T(key) + "</b></color>\n";
            string Remark(string key, params (string, object)[] values) => "<i><#9AA>" + T(key, values) + "</color></i>";
            string page = "<size=90%><align=left><align=center><size=115%><b><#F54>" + T("help.window_title") + "</color></b></size></align>\n" +
                Heading("help.h_property") + T("help.yours", ("claim", "Gordon's base"), ("w", 13), ("d", 30), ("role", "owner")) + "\n" +
                T("help.guests", ("guests", "Ingrid")) + "\n" + T("help.friends", ("friends", "Freeman")) + "\n" +
                Heading("help.h_commands") + T("help.commands") + "\n" +
                Text(map) + "\n<align=center>" +
                T("help.map_legend", ("yours", $"<{Yours}>"), ("white", $"<{White}>"), ("friends", $"<{Friend}>"), ("others", $"<{Other}>"), ("end", "</color>")) + "\n" +
                Remark("help.map_scale", ("m", 2)) + "</align>\n" + Remark("help.next") + "</align></size>";
            return Regex.Replace(page, "/claim [a-z]+(?: <name>| [0-9])?", m => "<#7DF>" + m.Value + "</color>");
        }

        private static int Occurrences(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, System.StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(part, i + part.Length, System.StringComparison.Ordinal)) n++;
            return n;
        }

        [Fact]
        public void TwoBasesSideBySide_FitOneWindow_WithTheWholeMap()
        {
            var map = Scene(TwoBases);
            Assert.Equal(new Mark(What.You, Whose.Yours), map[Mid, Mid]);
            int bytes = WindowParts.Bytes(Page(map));
            Assert.True(bytes <= WindowParts.MaxBytes, $"{bytes} bytes");
            Assert.Same(map, Fit(map, Page, WindowParts.MaxBytes));
        }

        [Fact]
        public void InTheMiddleOfTheLargestClaim_RingsGo_UntilTheWindowFits()
        {
            var map = Around(1f, 1f, new[] { Mine(1f, 1f, 25f) });
            Assert.True(WindowParts.Bytes(Page(map)) > WindowParts.MaxBytes);
            var fit = Fit(map, Page, WindowParts.MaxBytes);
            int n = fit.GetLength(0);
            Assert.True(n < Size && n >= MinSize && n % 2 == 1, $"{n} cells");
            Assert.Equal(new Mark(What.You, Whose.Yours), fit[n / 2, n / 2]);
            Assert.True(WindowParts.Bytes(Page(fit)) <= WindowParts.MaxBytes);
            var bigger = map;
            while (bigger.GetLength(0) > n + 2) bigger = Crop(bigger);
            Assert.True(WindowParts.Bytes(Page(bigger)) > WindowParts.MaxBytes);
        }

        [Fact]
        public void Crop_TakesTheOuterRing_YouStayInTheMiddle_NotBelowMinSize()
        {
            var map = Around(1f, 1f, buildings: new[] { (25f, 1f, Me), (23f, 1f, Me) });
            var inner = Crop(map);
            Assert.Equal(Size - 2, inner.GetLength(0));
            Assert.Equal(Size - 2, inner.GetLength(1));
            Assert.Equal(new Mark(What.You, Whose.Yours), inner[Mid - 1, Mid - 1]);
            Assert.Equal(1, Count(inner, What.Building));
            Assert.Equal(What.Building, inner[Mid - 1, 0].What);
            while (map.GetLength(0) > MinSize) map = Crop(map);
            Assert.Equal(MinSize, map.GetLength(0));
            Assert.Same(map, Crop(map));
        }

        [Fact]
        public void Text_NewColourOnlyWhereItChanges_NoneIsClosed()
        {
            string few = Text(Around(1f, 1f, buildings: new[] { (5f, 1f, Me), (-5f, 1f, Stan) }));
            Assert.Equal(3, Occurrences(few, "<#"));
            Assert.DoesNotContain("</color>", few);
            Assert.EndsWith("</indent></line-height></mspace>", few);
            Assert.Equal(39, Occurrences(Text(Scene(TwoBases)), "<#"));
        }

        [Fact]
        public void Text_ColumnsEmptyInEveryRow_GoIntoTheIndent_TheNStaysAboveTheMiddle()
        {
            const string Start = "<mspace=0.75em><line-height=0.19em><indent=";
            string east = Text(Around(1f, 1f, buildings: new[] { (-5f, 1f, Me) }));
            Assert.StartsWith(Start + "18.5em><b>N</b>" + new string('\n', Mid + 1) + $"<{White}>X  <{Yours}>#", east);
            string west = Text(Around(1f, 1f, buildings: new[] { (7f, 1f, Me) }));
            Assert.StartsWith(Start + "16.25em>   <b>N</b>\n", west);
            Assert.StartsWith(Start + "9.5em>" + new string(' ', Mid) + "<b>N</b>\n", Text(Around(1f, 1f, new[] { Mine(1f, 1f, 25f) })));
            string smaller = Text(Crop(Around(1f, 1f, buildings: new[] { (23f, 1f, Me) })));
            Assert.StartsWith(Start + "10.25em>" + new string(' ', Mid - 1) + "<b>N</b>\n", smaller);
        }
    }
}
