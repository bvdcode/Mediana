// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Documents.Word.BinaryWordData;

namespace Mediana.Documents.Word
{
    internal static class BinaryWordTabs
    {
        internal static IReadOnlyList<WordTabStop> Apply(IReadOnlyList<WordTabStop> original, ReadOnlySpan<byte> value, bool withTolerance)
        {
            int removed = Slice(value, 0, 1)[0];
            int cursor = 1 + removed * (withTolerance ? 4 : 2);
            int added = Slice(value, cursor, 1)[0];
            if (removed > 64 || added > 64 || value.Length != cursor + 1 + 3 * added)
            { throw new InvalidDataException("Invalid binary Word tab stops operand."); }
            List<WordTabStop> tabs = new(original);
            for (int i = 0; i < removed; i++)
            {
                double position = I16(value, 1 + 2 * i) / 20d;
                double tolerance = withTolerance ? U16(value, 1 + 2 * (removed + i)) / 20d : 0;
                tabs.RemoveAll(tab => Math.Abs(tab.Position - position) <= tolerance);
            }
            cursor++;
            for (int i = 0; i < added; i++)
            {
                double position = I16(value, cursor + 2 * i) / 20d;
                int flags = value[cursor + 2 * added + i];
                if ((flags & 0x38) != 0) { throw new NotSupportedException("Binary Word tab leaders are not supported."); }
                WordTabAlignment format = (flags & 7) switch
                {
                    0 or 6 => WordTabAlignment.Left,
                    1 => WordTabAlignment.Center,
                    2 => WordTabAlignment.Right,
                    3 => WordTabAlignment.Decimal,
                    _ => throw new NotSupportedException("Unsupported binary Word tab alignment.")
                };
                tabs.RemoveAll(tab => tab.Position == position);
                tabs.Add(new(position, format));
            }
            tabs.Sort(static (left, right) => left.Position.CompareTo(right.Position));
            return tabs.AsReadOnly();
        }
    }
}
