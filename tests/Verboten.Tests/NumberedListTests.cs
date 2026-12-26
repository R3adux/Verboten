using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class NumberedListTests
    {
        private const ulong Me = 76561198000000001UL, Other = 76561198000000002UL;
        private const ulong A = 76561198000000011UL, B = 76561198000000012UL, C = 76561198000000013UL;

        [Fact]
        public void Number_PicksFromTheListShown()
        {
            var lists = new NumberedLists();
            lists.Show(Me, "add", new[] { A, B, C }, 0f);
            Assert.True(lists.TryPick(Me, "add", "2", 1f, out ulong id));
            Assert.Equal(B, id);
            Assert.True(lists.TryPick(Me, "add", "3", 1f, out id));
            Assert.Equal(C, id);
        }

        [Fact]
        public void OnlyTheOwnList_OfThatCommand()
        {
            var lists = new NumberedLists();
            lists.Show(Me, "add", new[] { A }, 0f);
            Assert.False(lists.TryPick(Other, "add", "1", 1f, out _));
            Assert.False(lists.TryPick(Me, "remove", "1", 1f, out _));
        }

        [Fact]
        public void TheLastList_Counts()
        {
            var lists = new NumberedLists();
            lists.Show(Me, "add", new[] { A, B }, 0f);
            lists.Show(Me, "add", new[] { C }, 1f);
            Assert.True(lists.TryPick(Me, "add", "1", 2f, out ulong id));
            Assert.Equal(C, id);
            Assert.False(lists.TryPick(Me, "add", "2", 2f, out _));
        }

        [Fact]
        public void FiveMinutes_ThenItIsShownAgain()
        {
            var lists = new NumberedLists();
            lists.Show(Me, "owner", new[] { A }, 100f);
            Assert.True(lists.TryPick(Me, "owner", "1", 100f + NumberedLists.ValidFor, out _));
            Assert.False(lists.TryPick(Me, "owner", "1", 101f + NumberedLists.ValidFor, out _));
            lists.Show(Me, "owner", new[] { A }, 500f);
            lists.Clear();
            Assert.False(lists.TryPick(Me, "owner", "1", 500f, out _));
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("12", true)]
        [InlineData("0", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("-1", false)]
        [InlineData("1a", false)]
        [InlineData("1 2", false)]
        [InlineData("76561198000000001", false)]
        public void Numbers_AreShort_ASteamIdIsNone(string text, bool number) => Assert.Equal(number, NumberedLists.IsNumber(text));

        [Theory]
        [InlineData("0")]
        [InlineData("3")]
        [InlineData("999")]
        [InlineData("x")]
        public void NoSuchNumber(string text)
        {
            var lists = new NumberedLists();
            lists.Show(Me, "add", new[] { A, B }, 0f);
            Assert.False(lists.TryPick(Me, "add", text, 1f, out _));
        }
    }
}
