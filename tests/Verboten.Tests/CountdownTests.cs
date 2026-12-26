using System.Collections.Generic;
using Verboten.Core;
using Xunit;

namespace Verboten.Tests
{
    public class CountdownTests
    {
        private static List<int> Lines(int wait, float tick = 0.5f)
        {
            var shown = new List<int>();
            int next = Countdown.FirstLine(wait);
            for (float left = wait - tick; left > 0f; left -= tick)
            {
                int seconds = (int)System.Math.Ceiling(left);
                if (Countdown.IsDue(seconds, ref next)) shown.Add(seconds);
            }
            return shown;
        }

        [Fact]
        public void EveryFiveSeconds_AfterTheFirstLine()
        {
            Assert.Equal(new[] { 10, 5 }, Lines(15));
            Assert.Equal(new[] { 15, 10, 5 }, Lines(20));
            Assert.Equal(new[] { 5 }, Lines(10));
            Assert.Equal(new[] { 10, 5 }, Lines(12));
            Assert.Equal(11, Lines(60).Count);
        }

        [Fact]
        public void ShortWaits_OnlyTheFirstLine()
        {
            for (int wait = 2; wait < Countdown.ShortestWait; wait++) Assert.Empty(Lines(wait));
        }

        [Fact]
        public void AfterAPause_TheNextLineOnly_NeverTheOldOnes()
        {
            int next = Countdown.FirstLine(60);
            Assert.False(Countdown.IsDue(57, ref next));
            Assert.True(Countdown.IsDue(33, ref next));
            Assert.False(Countdown.IsDue(32, ref next));
            Assert.True(Countdown.IsDue(30, ref next));
        }

        [Fact]
        public void TheLastSecond_SaysNothing()
        {
            int next = 5;
            Assert.False(Countdown.IsDue(1, ref next));
        }
    }
}
