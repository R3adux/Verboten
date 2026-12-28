using System.Collections.Generic;
using System.Globalization;

namespace Verboten.Core
{
    public sealed class NumberedLists
    {
        public const float ValidFor = 300f;
        private const int MaxDigits = 3;

        private readonly Dictionary<ulong, (List<ulong> Ids, float Until)> _shown = new Dictionary<ulong, (List<ulong>, float)>();

        public void Show(ulong reader, IEnumerable<ulong> ids, float now) => _shown[reader] = (new List<ulong>(ids), now + ValidFor);

        public ulong Pick(ulong reader, string text, float now)
        {
            if (text == null || text.Length > MaxDigits || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return 0;
            if (!_shown.TryGetValue(reader, out var list) || now > list.Until || number < 1 || number > list.Ids.Count) return 0;
            return list.Ids[number - 1];
        }

        public void Clear() => _shown.Clear();
    }
}
