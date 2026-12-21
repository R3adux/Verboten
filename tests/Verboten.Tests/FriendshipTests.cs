using System.Collections.Generic;
using System.Linq;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class FriendshipTests
    {
        private const ulong Ann = 76561198000000011UL;
        private const ulong Ben = 76561198000000012UL;
        private const ulong Cid = 76561198000000013UL;

        [Fact]
        public void Friends_BothWays()
        {
            var f = Friendships.None.With(Ann, Ben);
            Assert.True(f.Are(Ann, Ben));
            Assert.True(f.Are(Ben, Ann));
            Assert.False(f.Are(Ann, Cid));
            Assert.Equal(1, f.Count);
            Assert.Equal(new[] { Ben }, f.Of(Ann).ToArray());
            Assert.Equal(new[] { Ann }, f.Of(Ben).ToArray());
            Assert.Empty(f.Of(Cid));
        }

        [Fact]
        public void EndedByEither_EndedForBoth()
        {
            var f = Friendships.None.With(Ann, Ben).With(Ann, Cid);
            var ended = f.Without(Ben, Ann);
            Assert.False(ended.Are(Ann, Ben));
            Assert.False(ended.Are(Ben, Ann));
            Assert.True(ended.Are(Ann, Cid));
            Assert.Empty(ended.Of(Ben));
            Assert.True(f.Are(Ann, Ben));
        }

        [Fact]
        public void NothingToChange_SameSet()
        {
            var f = Friendships.None.With(Ann, Ben);
            Assert.Same(f, f.With(Ben, Ann));
            Assert.Same(f, f.Without(Ann, Cid));
            Assert.Same(f, f.With(Ann, Ann));
            Assert.Same(f, f.With(Ann, 0));
            Assert.False(f.Are(Ann, Ann));
            Assert.Same(Friendships.None, f.Without(Ann, Ben));
        }

        [Fact]
        public void SavedAndRead_EachPairOnce()
        {
            var f = Friendships.None.With(Ann, Ben).With(Cid, Ann);
            var saved = f.ToList();
            Assert.Equal(2, saved.Count);
            var read = Friendships.From(saved.Concat(new[] { null, new Friendship { A = Ben, B = Ben }, new Friendship { A = 0, B = Cid } }));
            Assert.Equal(2, read.Count);
            Assert.True(read.Are(Ben, Ann));
            Assert.True(read.Are(Ann, Cid));
            Assert.False(read.Are(Ben, Cid));
            Assert.Same(Friendships.None, Friendships.From(null));
            Assert.Same(Friendships.None, Friendships.From(new List<Friendship>()));
        }
    }
}
