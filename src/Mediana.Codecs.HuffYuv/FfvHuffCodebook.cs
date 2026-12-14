// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.HuffYuv
{
    internal class FfvHuffCodebook(int symbolCount)
    {
        private const int PrefixBits = 12;
        private readonly int[] prefix = new int[1 << PrefixBits];
        private readonly ushort[] ordered = new ushort[symbolCount];
        private readonly uint[] starts = new uint[HuffYuvLengths.LengthCount];
        private readonly int[] counts = new int[HuffYuvLengths.LengthCount];
        private readonly int[] offsets = new int[HuffYuvLengths.LengthCount];
        private readonly uint[] thresholds = new uint[HuffYuvLengths.LengthCount];
        private int longestCode;

        internal void Build(ReadOnlySpan<byte> lengths)
        {
            HuffYuvLengths.GetCanonicalStarts(lengths, counts, starts);
            prefix.AsSpan().Clear();
            Span<int> used = stackalloc int[HuffYuvLengths.LengthCount];
            used.Clear();
            int offset = 0;
            longestCode = PrefixBits;
            for (int length = PrefixBits + 1; length < offsets.Length; length++)
            {
                offsets[length] = offset;
                thresholds[length] = starts[length] << (32 - length);
                offset += counts[length];
                if (counts[length] != 0)
                {
                    longestCode = length;
                }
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
            int first = PrefixBits + 1;
            int last = longestCode;
            while (first < last)
            {
                int middle = (first + last) / 2;
                if (lookahead < thresholds[middle])
                {
                    first = middle + 1;
                }
                else
                {
                    last = middle;
                }
            }
            uint index = (lookahead >> (32 - first)) - starts[first];
            if (index >= (uint)counts[first])
            {
                throw new InvalidDataException("The FFVHUFF packet contains an invalid Huffman code.");
            }
            bits.Skip(first);
            return ordered[offsets[first] + (int)index];
        }
    }
}
