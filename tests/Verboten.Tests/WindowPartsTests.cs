using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class WindowPartsTests
    {
        private const char VT = WindowParts.VerticalTab, LS = WindowParts.LineSeparator;
        private static readonly Regex Tags = new Regex(@"<(?:#[0-9A-Fa-f]{3,8}|/?(?:b|i|color|size|align|mspace|line-height|indent)(?:=[^<>]*)?)>");

        private static List<string> Split(string text, int max) => WindowParts.Split(text, max);

        private static string Visible(string text) => Regex.Replace(Tags.Replace(text, ""), "[\n\v\u2028 ]", "");

        private static void AllFit_NothingLost(string text, int max)
        {
            var parts = Split(text, max);
            var joined = new StringBuilder();
            foreach (var p in parts)
            {
                Assert.True(WindowParts.Bytes(p) <= max, $"{WindowParts.Bytes(p)} > {max}: {p}");
                Assert.NotEqual("", Visible(p));
                joined.Append(Visible(p));
            }
            Assert.Equal(Visible(text), joined.ToString());
        }

        private static string Page(int sections, int lines)
        {
            var sb = new StringBuilder("<size=90%><align=left><align=center><size=115%><b><#FF5A4F>Verboten – Hausordnung</color></b></size></align>");
            for (int s = 0; s < sections; s++)
            {
                sb.Append("\n<#F5A623><b>Abschnitt ").Append(s).Append("</b></color>");
                for (int l = 0; l < lines; l++)
                    sb.Append(VT).Append("Zeile ").Append(l).Append(": Grundstück, Gäste, Größe – <#7FD3FF>/claim help 2</color> für mehr.");
            }
            sb.Append("\n<mspace=0.75em><line-height=-0.24em>            <b>N</b>");
            for (int r = 0; r < 25; r++) sb.Append(VT).Append(r % 3 == 0 ? "" : "      <#6CCB5F>......</color>  <#FF5A4F>##•</color>");
            sb.Append("</line-height></mspace>\n<i><#9AA0A6>Seite 1 von 3</color></i></align></size>");
            return sb.ToString();
        }

        [Fact]
        public void TheLimit_IsTheGamesBufferLessTheFrame_WithRoomToSpare() => Assert.Equal(1400 - 5 - 15, WindowParts.MaxBytes);

        [Fact]
        public void Bytes_AsTheGameSendsThem_Utf8()
        {
            Assert.Equal(1, WindowParts.Bytes("a"));
            Assert.Equal(1, WindowParts.Bytes(VT.ToString()));
            Assert.Equal(2, WindowParts.Bytes("ä"));
            Assert.Equal(3, WindowParts.Bytes(LS.ToString()));
            Assert.Equal(3, WindowParts.Bytes("•"));
            Assert.Equal(4, WindowParts.Bytes("😀"));
        }

        [Fact]
        public void AWindowThatFits_ComesBackUnchanged()
        {
            string text = new string('ä', 50);
            Assert.Equal(new[] { text }, Split(text, 100));
            Assert.Equal(new[] { "" }, Split(null, 100));
            Assert.Equal(2, Split(text + "a", 100).Count);
        }

        [Fact]
        public void HelpPages_EveryPartFits_NothingLost_NoTagCut()
        {
            foreach (int max in new[] { 1380, 900, 500, 300, 200 })
                foreach (var (sections, lines) in new[] { (1, 3), (2, 6), (4, 10) })
                    AllFit_NothingLost(Page(sections, lines), max);
        }

        [Fact]
        public void BetweenSections_First()
        {
            string a = new string('a', 40), b = new string('b', 40), c = new string('c', 40);
            Assert.Equal(new[] { a + VT + a, b + VT + b + "\n" + c }, Split(a + VT + a + "\n" + b + VT + b + "\n" + c, 125));
        }

        [Fact]
        public void TwoParts_AsEvenAsPossible()
        {
            string s = new string('s', 30);
            Assert.Equal(new[] { s + "\n" + s, s + "\n" + s }, Split(s + "\n" + s + "\n" + s + "\n" + s, 100));
        }

        [Fact]
        public void ThenBetweenLines_ThenWords_ThenAnywhere()
        {
            string line = new string('l', 40);
            Assert.Equal(new[] { line + LS + line, line }, Split(line + LS + line + LS + line, 90));
            Assert.Equal(new[] { "aaaa bbbb", "cccc dddd" }, Split("aaaa bbbb cccc dddd", 10));
            Assert.Equal(new[] { "aaaaa", "aaaaa", "aa" }, Split("aaaaaaaaaaaa", 5));
        }

        [Fact]
        public void OpenTags_StartTheNextPart_ClosedOnesDoNot()
        {
            string a = new string('a', 30), b = new string('b', 30);
            Assert.Equal(new[] { "<size=90%><b>Titel</b>" + VT + "<#6CCB5F>" + a + "</color>", "<size=90%><i>" + b + "</i></size>" },
                Split("<size=90%><b>Titel</b>" + VT + "<#6CCB5F>" + a + "</color>" + VT + "<i>" + b + "</i></size>", 70));
            a = new string('a', 40);
            b = new string('b', 40);
            Assert.Equal(new[] { "<#6CCB5F>" + a, "<#6CCB5F>" + b }, Split("<#6CCB5F>" + a + VT + b + "</color>", 50));
        }
        [Fact]
        public void Placeholders_AreText_NotTags()
        {
            Assert.Equal(new[] { "/claim add <player>", new string('x', 30) }, Split("/claim add <player> " + new string('x', 30), 40));
        }

        [Fact]
        public void MapRows_KeepTheirLeadingSpaces_EmptyRowsAtTheCutGo()
        {
            string row = "   <#6CCB5F>....</color>";
            var parts = Split("<mspace=0.75em>" + row + VT + VT + VT + row + VT + row, 65);
            Assert.Equal("<mspace=0.75em>" + row, parts[0]);
            Assert.Equal("<mspace=0.75em>" + row + VT + row, parts[1]);
        }

        [Fact]
        public void NeverCutsInsideATag_OrBetweenTheHalvesOfACharacter()
        {
            string emoji = "😀😀😀😀😀";
            Assert.Equal(new[] { "😀😀", "😀😀", "😀" }, Split(emoji, 9));
            var parts = Split("<#6CCB5F>aaaaaaaaaa</color>", 12);
            Assert.Equal(new[] { "<#6CCB5F>aaa", "<#6CCB5F>aaa", "<#6CCB5F>aaa", "<#6CCB5F>a" }, parts);
            Assert.All(parts, p => Assert.DoesNotMatch("<[^>]*$", p));
            Assert.All(parts, p => Assert.DoesNotMatch("^[^<]*>", p));
        }
    }
}
