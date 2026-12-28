using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class NumberedListTests
    {
        private const ulong Me = 76561198000000001UL, Other = 76561198000000002UL;
        private const ulong A = 76561198000000011UL, B = 76561198000000012UL, C = 76561198000000013UL;

        [Fact]
        public void Number_PicksFromTheListShown_ToThisPlayerOnly()
        {
            var lists = new NumberedLists();
            lists.Show(Me, new[] { A, B, C }, 0f);
            Assert.Equal(B, lists.Pick(Me, "2", 1f));
            Assert.Equal(C, lists.Pick(Me, "3", 1f));
            Assert.Equal(0UL, lists.Pick(Other, "1", 1f));
        }

        [Fact]
        public void TheLastList_Counts()
        {
            var lists = new NumberedLists();
            lists.Show(Me, new[] { A, B }, 0f);
            lists.Show(Me, new[] { C }, 1f);
            Assert.Equal(C, lists.Pick(Me, "1", 2f));
            Assert.Equal(0UL, lists.Pick(Me, "2", 2f));
        }

        [Fact]
        public void FiveMinutes_ThenItIsShownAgain()
        {
            var lists = new NumberedLists();
            lists.Show(Me, new[] { A }, 100f);
            Assert.Equal(A, lists.Pick(Me, "1", 100f + NumberedLists.ValidFor));
            Assert.Equal(0UL, lists.Pick(Me, "1", 101f + NumberedLists.ValidFor));
            lists.Show(Me, new[] { A }, 500f);
            lists.Clear();
            Assert.Equal(0UL, lists.Pick(Me, "1", 500f));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("3")]
        [InlineData("999")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("-1")]
        [InlineData("1a")]
        [InlineData("1 2")]
        [InlineData("x")]
        [InlineData("76561198000000011")]
        public void NoSuchNumber(string text)
        {
            var lists = new NumberedLists();
            lists.Show(Me, new[] { A, B }, 0f);
            Assert.Equal(0UL, lists.Pick(Me, text, 1f));
        }
    }
}
