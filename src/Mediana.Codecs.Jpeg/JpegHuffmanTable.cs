// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegHuffmanTable
    {
        private const int PrefixBits = 9;
        private readonly ushort[] prefixes = new ushort[1 << PrefixBits];
        private readonly int[] first = new int[17];
        private readonly int[] counts = new int[17];
        private readonly int[] offsets = new int[17];
        private readonly byte[] symbols;

        internal JpegHuffmanTable(ReadOnlySpan<byte> lengths, ReadOnlySpan<byte> values)
        {
            int code = 0;
            int offset = 0;
            for (int length = 1; length <= 16; length++)
            {
                int count = lengths[length - 1];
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
            symbols = values.ToArray();
            for (int length = 1; length <= PrefixBits; length++)
            {
                int width = 1 << (PrefixBits - length);
                for (int i = 0; i < counts[length]; i++)
                {
                    ushort entry = (ushort)((length << 8) | symbols[offsets[length] + i]);
                    prefixes.AsSpan((first[length] + i) * width, width).Fill(entry);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Decode(ref JpegEntropyReader bits)
        {
            int entry = prefixes[bits.PeekPrefix(PrefixBits)];
            if (entry == 0) { return DecodeLong(ref bits); }
            bits.Consume(entry >> 8);
            return entry & 255;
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
