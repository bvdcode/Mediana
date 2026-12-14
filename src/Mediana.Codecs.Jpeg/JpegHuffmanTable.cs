// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegHuffmanTable
    {
        private const int PrefixBits = 9;
        // Low byte: symbol. Two nibbles: code width and optional code + amplitude width.
        // High half: signed amplitude for sequential DCT scans.
        private const int CodeShift = 8;
        private const int CombinedShift = 12;
        private const int AmplitudeShift = 16;
        private const int WidthMask = 15;
        private readonly int[] prefixes = new int[1 << PrefixBits];
        private readonly int[] first = new int[17];
        private readonly byte[] counts = new byte[17];
        private readonly int[] offsets = new int[17];
        private byte[] symbols = [];
        private int symbolCount;

        internal JpegHuffmanTable(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> values)
        {
            Define(lengths, values);
        }

        internal void Define(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> values)
        {
            if (symbolCount > 0 && counts.AsSpan(1).SequenceEqual(lengths) && symbols.AsSpan(0, symbolCount).SequenceEqual(values))
            {
                return;
            }
            symbolCount = 0;
            int code = 0;
            int offset = 0;
            for (int length = 1; length <= 16; length++)
            {
                byte count = lengths[length - 1];
                if (code + count >= (1 << length))
                {
                    throw new InvalidDataException("JPEG Huffman table is oversubscribed or uses a reserved all-one code.");
                }
                first[length] = code;
                counts[length] = count;
                offsets[length] = offset;
                offset += count;
                code = (code + count) << 1;
            }
            if (offset == 0 || offset > 256 || offset != values.Length)
            {
                throw new InvalidDataException("JPEG Huffman symbol count is invalid.");
            }
            if (symbols.Length < offset)
            {
                symbols = new byte[offset];
            }
            values.CopyTo(symbols);
            Array.Clear(prefixes);
            BuildPrefixes();
            symbolCount = offset;
        }

        private void BuildPrefixes()
        {
            for (int length = 1; length <= PrefixBits; length++)
            {
                int width = 1 << (PrefixBits - length);
                for (int i = 0; i < counts[length]; i++)
                {
                    int symbol = symbols[offsets[length] + i];
                    int entry = (length << CodeShift) | symbol;
                    Span<int> entries = prefixes.AsSpan((first[length] + i) * width, width);
                    int size = symbol & 15;
                    if (length + size > PrefixBits)
                    {
                        entries.Fill(entry);
                        continue;
                    }
                    for (int j = 0; j < width; j++)
                    {
                        int value = j >> (PrefixBits - length - size);
                        if (size > 0 && value < (1 << (size - 1))) { value -= (1 << size) - 1; }
                        entries[j] = entry | ((length + size) << CombinedShift) | (value << AmplitudeShift);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Decode(ref JpegEntropyReader bits)
        {
            return DecodePrefix(ref bits, prefixes[bits.PeekPrefix(PrefixBits)]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int DecodePrefix(ref JpegEntropyReader bits, int entry)
        {
            if (entry == 0) { return DecodeLong(ref bits); }
            bits.Consume((entry >> CodeShift) & WidthMask);
            return entry & 255;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int DecodeSequential(ref JpegEntropyReader bits, out int value)
        {
            int entry = prefixes[bits.PeekPrefix(PrefixBits)];
            int total = (entry >> CombinedShift) & WidthMask;
            if (total != 0)
            {
                bits.Consume(total);
                value = entry >> AmplitudeShift;
                return entry & 255;
            }
            return DecodeSeparate(ref bits, entry, out value);
        }

        private int DecodeSeparate(ref JpegEntropyReader bits, int entry, out int value)
        {
            int symbol = DecodePrefix(ref bits, entry);
            value = bits.Receive(symbol & 15);
            return symbol;
        }

        private int DecodeLong(ref JpegEntropyReader bits)
        {
            int prefix = bits.PeekPrefix(16);
            for (int length = PrefixBits + 1; length <= 16; length++)
            {
                int index = (prefix >> (16 - length)) - first[length];
                if ((uint)index < (uint)counts[length])
                {
                    bits.Consume(length);
                    return symbols[offsets[length] + index];
                }
            }
            throw new InvalidDataException("JPEG entropy data contains an undefined Huffman code.");
        }
    }
}
