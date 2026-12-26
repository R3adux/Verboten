namespace Verboten.Core
{
    public static class Countdown
    {
        public const int Every = 5, ShortestWait = 10;

        public static int FirstLine(int wait) => wait >= ShortestWait ? Below(wait) : 0;

        public static bool IsDue(int left, ref int next)
        {
            if (left < 2 || left > next) return false;
            next = Below(left);
            return true;
        }

        private static int Below(int seconds) => (seconds - 1) / Every * Every;
    }
}
