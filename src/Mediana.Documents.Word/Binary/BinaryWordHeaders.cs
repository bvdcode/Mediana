// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class BinaryWordHeaders(BinaryWordData data, BinaryWordText text, int sectionCount, BinaryWordParagraphs paragraphs, Action<string> warn)
    {
        private const int StoryTypes = 6;
        private readonly IReadOnlyList<WordBlock>?[] _previous = new IReadOnlyList<WordBlock>?[StoryTypes];
        private readonly ReadOnlyMemory<byte> _table = ValidateTable(data.Table(11), data.HeaderCharacters, sectionCount, warn);
        private int _position = StoryTypes * 4;

        internal (WordMarginContent Header, WordMarginContent Footer) Next()
        {
            for (int i = 0; i < StoryTypes; i++)
            {
                if (_table.IsEmpty) { break; }
                int first = BinaryWordData.I32(_table.Span, _position);
                int after = BinaryWordData.I32(_table.Span, _position + 4);
                _position += 4;
                if (first == after) { continue; }
                if (first < 0 || after <= first || after >= data.HeaderCharacters)
                { throw new InvalidDataException("Invalid binary Word header or footer range."); }
                int start = data.HeaderStart + first, last = data.HeaderStart + after - 1;
                if (text.Text[last] != '\r') { throw new InvalidDataException("Binary Word header or footer has no guard paragraph mark."); }
                _previous[i] = paragraphs.Read(start, last);
            }
            return (new(_previous[1] ?? [], _previous[4] ?? [], _previous[0] ?? []),
                new(_previous[3] ?? [], _previous[5] ?? [], _previous[2] ?? []));
        }

        internal static ReadOnlyMemory<byte> ValidateTable(ReadOnlyMemory<byte> entries, int characters, int sections, Action<string> warn)
        {
            if (characters == 0)
            {
                if (entries.IsEmpty) { return default; }
                int expectedWithoutSentinel = (int)Math.Min(int.MaxValue, ((1L + sections) * StoryTypes + 1) * 4);
                if ((entries.Length == expectedWithoutSentinel || entries.Length == (long)expectedWithoutSentinel + 4)
                    && !entries.Span.ContainsAnyExcept((byte)0))
                {
                    warn("The binary Word header and footer table is empty despite being present.");
                    return default;
                }
            }
            if (entries.Length != ((long)(1 + sections) * StoryTypes + 2) * 4
                || BinaryWordData.I32(entries.Span, entries.Length - 8) != characters - 1)
            { throw new InvalidDataException("Invalid binary Word headers table."); }
            return entries;
        }
    }
}
