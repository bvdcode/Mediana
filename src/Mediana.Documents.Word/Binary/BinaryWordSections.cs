// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal static class BinaryWordSections
    {
        internal static IReadOnlyList<BinaryWordSection> Read(BinaryWordData data, CancellationToken token)
        {
            ReadOnlySpan<byte> table = data.Table(6).Span;
            if (table.Length < 20 || (table.Length - 4) % 16 != 0 || BinaryWordData.I32(table, 0) != 0)
            { throw new InvalidDataException("Invalid binary Word section table."); }
            int count = (table.Length - 4) / 16;
            BinaryWordSection[] result = new BinaryWordSection[count];
            WordSectionStart next = WordSectionStart.NextPage;
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                int start = BinaryWordData.I32(table, i * 4), end = BinaryWordData.I32(table, (i + 1) * 4);
                if (start < 0 || start > data.MainCharacters || end < start || (i < count - 1 && end > data.MainCharacters))
                { throw new InvalidDataException("Invalid binary Word section character range."); }
                int fc = BinaryWordData.I32(table, (count + 1) * 4 + i * 12 + 2);
                ReadOnlySpan<byte> properties = fc == -1 ? default
                    : BinaryWordData.Slice(data.Word, fc + 2, BinaryWordData.U16(data.Word, fc));
                (WordPageGeometry geometry, WordSectionStart kind, bool titlePage) = Geometry(properties);
                result[i] = new(start, Math.Min(end, data.MainCharacters), geometry, next, titlePage);
                next = kind;
            }
            if (result[^1].End != data.MainCharacters) { throw new InvalidDataException("Binary Word sections do not cover the main text."); }
            return result;
        }

        private static (WordPageGeometry Geometry, WordSectionStart Break, bool TitlePage) Geometry(ReadOnlySpan<byte> properties)
        {
            WordSectionStart kind = WordSectionStart.NextPage;
            bool titlePage = false;
            double width = 612, height = 792, header = 36, footer = 36, gutter = 0;
            double? left = null, right = null, top = null, bottom = null;
            BinaryWordModifier sprm = new(properties);
            while (sprm.MoveNext())
            {
                switch (sprm.Code)
                {
                    case 0x3009:
                        kind = sprm.Byte switch
                        {
                            0 => WordSectionStart.Continuous,
                            2 => WordSectionStart.NextPage,
                            3 => WordSectionStart.EvenPage,
                            4 => WordSectionStart.OddPage,
                            _ => throw new NotSupportedException("Unsupported binary Word section break.")
                        };
                        break;
                    case 0x300a: titlePage = sprm.Byte != 0; break;
                    case 0x500b when sprm.Unsigned != 0: throw new NotSupportedException("Multi-column binary Word layout is not supported.");
                    case 0xb017: header = sprm.Unsigned / 20d; break;
                    case 0xb018: footer = sprm.Unsigned / 20d; break;
                    case 0xb01f: width = sprm.Unsigned / 20d; break;
                    case 0xb020: height = sprm.Unsigned / 20d; break;
                    case 0xb021: left = sprm.Unsigned / 20d; break;
                    case 0xb022: right = sprm.Unsigned / 20d; break;
                    case 0x9023: top = Math.Abs((int)sprm.Signed) / 20d; break;
                    case 0x9024: bottom = Math.Abs((int)sprm.Signed) / 20d; break;
                    case 0xb025: gutter = sprm.Unsigned / 20d; break;
                }
            }
            if (left is null || right is null || top is null || bottom is null)
            { throw new InvalidDataException("Binary Word section margins are missing."); }
            if (left + right + gutter >= width || top + bottom >= height)
            { throw new InvalidDataException("Binary Word section margins leave no printable body."); }
            return (new(width, height, left.Value + gutter, right.Value, top.Value, bottom.Value, header, footer), kind, titlePage);
        }
    }
}
