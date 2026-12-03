// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class BinaryWordFormatIndex
    {
        private readonly BinaryWordFormatRun[] _runs;

        internal BinaryWordFormatIndex(BinaryWordData data, bool paragraph, CancellationToken token)
        {
            ReadOnlySpan<byte> plc = data.Table(paragraph ? 13 : 12).Span;
            if (plc.IsEmpty) { _runs = []; return; }
            if (plc.Length < 4 || (plc.Length - 4) % 8 != 0)
            { throw new InvalidDataException("Invalid binary Word formatting index."); }
            int pages = (plc.Length - 4) / 8;
            List<BinaryWordFormatRun> runs = [];
            int width = paragraph ? 13 : 1;
            for (int i = 0; i < pages; i++)
            {
                token.ThrowIfCancellationRequested();
                int number = BinaryWordData.I32(plc, (pages + 1 + i) * 4) & 0x3fffff;
                int pageOffset = checked(number * 512);
                ReadOnlySpan<byte> page = BinaryWordData.Slice(data.Word, pageOffset, 512);
                int count = page[511], entries = (count + 1) * 4;
                if (entries + width * count > 511) { throw new InvalidDataException("Invalid binary Word formatting page."); }
                for (int j = 0; j < count; j++)
                {
                    int start = BinaryWordData.I32(page, j * 4), end = BinaryWordData.I32(page, (j + 1) * 4);
                    if (start < 0 || end <= start || runs.Count != 0 && runs[^1].End > start)
                    { throw new InvalidDataException("Unordered binary Word formatting runs."); }
                    int offset = page[entries + j * width] * 2;
                    ReadOnlyMemory<byte> properties = default;
                    if (offset != 0)
                    {
                        if (offset < entries + width * count || offset >= 511) { throw new InvalidDataException("Invalid binary Word run offset."); }
                        int size = page[offset++];
                        if (paragraph)
                        {
                            size = size == 0 ? BinaryWordData.Slice(page, offset++, 1)[0] * 2 : size * 2 - 1;
                            if (size < 2) { throw new InvalidDataException("Binary Word paragraph style is missing."); }
                        }
                        _ = BinaryWordData.Slice(page[..511], offset, size);
                        properties = data.Word.AsMemory(pageOffset + offset, size);
                    }
                    runs.Add(new(start, end, properties));
                }
            }
            _runs = runs.ToArray();
        }

        internal BinaryWordFormatRun Find(int offset)
        {
            int min = 0, max = _runs.Length - 1;
            while (min <= max)
            {
                int mid = min + (max - min) / 2;
                BinaryWordFormatRun run = _runs[mid];
                if (offset < run.Start) { max = mid - 1; }
                else if (offset >= run.End) { min = mid + 1; }
                else { return run; }
            }
            return new(offset, min < _runs.Length ? _runs[min].Start : int.MaxValue, default);
        }
    }
}
