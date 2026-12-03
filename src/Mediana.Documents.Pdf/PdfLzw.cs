// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal static class PdfLzw
    {
        private const int ClearTable = 256, EndOfData = 257, FirstEntry = 258, TableSize = 4096;

        internal static int Read(ReadOnlySpan<byte> source, ref PdfFilterOutput output, int earlyChange, CancellationToken token)
        {
            if (earlyChange is not (0 or 1)) { throw new InvalidDataException("Invalid PDF LZW EarlyChange."); }
            Span<ushort> prefixes = stackalloc ushort[TableSize];
            Span<byte> suffixes = stackalloc byte[TableSize];
            Span<byte> sequence = stackalloc byte[TableSize];
            uint input = 0;
            int position = 0, bits = 0, width = 9, next = FirstEntry, previous = -1;
            bool initialized = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                while (bits < width)
                {
                    if (position >= source.Length) { throw new InvalidDataException("Truncated PDF LZW stream."); }
                    input = (input << 8) | source[position++];
                    bits += 8;
                }
                bits -= width;
                int code = (int)((input >> bits) & ((1u << width) - 1));
                if (code == ClearTable)
                {
                    initialized = true;
                    next = FirstEntry;
                    width = 9;
                    previous = -1;
                    continue;
                }
                if (!initialized) { throw new InvalidDataException("PDF LZW data must start with a clear-table code."); }
                if (code == EndOfData)
                {
                    if ((input & ((1u << bits) - 1)) != 0) { throw new InvalidDataException("Invalid PDF LZW padding."); }
                    return position;
                }
                if (code > next || code == next && previous < 0) { throw new InvalidDataException("Invalid PDF LZW dictionary reference."); }

                bool repeatFirst = code == next;
                int entry = repeatFirst ? previous : code;
                int first = sequence.Length;
                while (entry >= FirstEntry)
                {
                    sequence[--first] = suffixes[entry];
                    entry = prefixes[entry];
                }
                byte initial = (byte)entry;
                sequence[--first] = initial;
                output.Write(sequence[first..]);
                if (repeatFirst) { output.Write(initial); }
                if (previous >= 0 && next < TableSize)
                {
                    prefixes[next] = (ushort)previous;
                    suffixes[next++] = initial;
                    if (width < 12 && next + earlyChange == 1 << width) { width++; }
                }
                previous = code;
            }
        }
    }
}
