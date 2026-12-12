// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.HuffYuv
{
    internal class FfvHuffCodebook(int symbolCount)
    {
        private const int PrefixBits = ByteHuffmanTable.PrefixBits;
        private readonly int[] prefix = new int[1 << PrefixBits];
        private readonly ushort[] ordered = new ushort[symbolCount];
        private readonly uint[] starts = new uint[HuffYuvLengths.LengthCount];
        private readonly int[] counts = new int[HuffYuvLengths.LengthCount];
        private readonly int[] offsets = new int[HuffYuvLengths.LengthCount];

        internal void Build(ReadOnlySpan<byte> lengths)
        {
            HuffYuvLengths.GetCanonicalStarts(lengths, counts, starts);
            prefix.AsSpan().Clear();
            Span<int> used = stackalloc int[HuffYuvLengths.LengthCount];
            used.Clear();
            int offset = 0;
            for (int length = PrefixBits + 1; length < offsets.Length; length++)
            {
                offsets[length] = offset;
                offset += counts[length];
            }
            for (int symbol = 0; symbol < lengths.Length; symbol++)
            {
                int length = lengths[symbol];
                if (length == 0)
                {
                    continue;
                }
                int index = used[length]++;
                if (length <= PrefixBits)
                {
                    int extra = PrefixBits - length;
                    int code = (int)starts[length] + index;
                    prefix.AsSpan(code << extra, 1 << extra).Fill((length << 16) | symbol);
                }
                else
                {
                    ordered[offsets[length] + index] = (ushort)symbol;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Decode(ref WordSwappedBitReader bits)
        {
            int entry = prefix[(int)bits.Peek(PrefixBits)];
            if (entry == 0)
            {
                return DecodeLong(ref bits);
            }
            bits.Skip(entry >> 16);
            return (ushort)entry;
        }

        private int DecodeLong(ref WordSwappedBitReader bits)
        {
            uint lookahead = bits.Peek(32);
            for (int length = PrefixBits + 1; length < counts.Length; length++)
            {
                uint index = (lookahead >> (32 - length)) - starts[length];
                if (index < (uint)counts[length])
                {
                    bits.Skip(length);
                    return ordered[offsets[length] + (int)index];
                }
            }
            throw new InvalidDataException("The FFVHUFF packet contains an invalid Huffman code.");
        }
    }
}
