// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class BinaryWordHeaders(BinaryWordData data, BinaryWordText text, int sectionCount, BinaryWordParagraphs paragraphs)
    {
        private const int StoryTypes = 6;
        private readonly IReadOnlyList<WordBlock>?[] _previous = new IReadOnlyList<WordBlock>?[StoryTypes];
        private readonly ReadOnlyMemory<byte> _table = ReadTable(data, sectionCount);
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

        private static ReadOnlyMemory<byte> ReadTable(BinaryWordData data, int sections)
        {
            ReadOnlyMemory<byte> entries = data.Table(11);
            if (entries.IsEmpty && data.HeaderCharacters == 0) { return default; }
            if (entries.Length != ((long)(1 + sections) * StoryTypes + 2) * 4
                || BinaryWordData.I32(entries.Span, entries.Length - 8) != data.HeaderCharacters - 1)
            { throw new InvalidDataException("Invalid binary Word headers table."); }
            return entries;
        }
    }
}
