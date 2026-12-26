using System.Collections.Generic;
using System.Globalization;

namespace Verboten.Core
{
    public sealed class NumberedLists
    {
        public const float ValidFor = 300f;
        private const int MaxDigits = 3;

        private readonly Dictionary<(ulong, string), (List<ulong> Ids, float Until)> _shown =
            new Dictionary<(ulong, string), (List<ulong>, float)>();

        public static bool IsNumber(string text) =>
            text != null && text.Length <= MaxDigits && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _);

        public void Show(ulong reader, string command, IEnumerable<ulong> ids, float now) =>
            _shown[(reader, command)] = (new List<ulong>(ids), now + ValidFor);

        public bool TryPick(ulong reader, string command, string text, float now, out ulong id)
        {
            id = 0;
            if (!IsNumber(text) || !_shown.TryGetValue((reader, command), out var list) || now > list.Until) return false;
            int number = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
            if (number < 1 || number > list.Ids.Count) return false;
            id = list.Ids[number - 1];
            return true;
        }

        public void Clear() => _shown.Clear();
    }
}
