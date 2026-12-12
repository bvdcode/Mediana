// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvCodebook
    {
        internal const int Symbols = ByteHuffmanTable.SymbolCount;
        private const int MaximumLength = 31;
        private readonly short[] storage = new short[ByteHuffmanTable.StorageLength];

        internal HuffYuvCodebook(ReadOnlySpan<byte> lengths, ReadOnlySpan<uint> codes)
        {
            ByteHuffmanTable.Build(lengths, codes, storage);
        }

        internal static HuffYuvCodebook Read(ReadOnlySpan<byte> data, ref int offset)
        {
            Span<byte> lengths = stackalloc byte[Symbols];
            ReadLengths(data, lengths, ref offset);
            Span<int> counts = stackalloc int[MaximumLength + 1];
            counts.Clear();
            foreach (byte length in lengths)
            {
                counts[length]++;
            }
            Span<uint> starts = stackalloc uint[MaximumLength + 1];
            uint next = 0;
            for (int length = MaximumLength; length > 0; length--)
            {
                starts[length] = next;
                next += (uint)counts[length];
                if ((next & 1) != 0) { throw InvalidTable(); }
                next >>= 1;
            }
            if (next != 1) { throw InvalidTable(); }

            Span<uint> codes = stackalloc uint[Symbols];
            for (int symbol = 0; symbol < Symbols; symbol++)
            {
                int length = lengths[symbol];
                if (length != 0) { codes[symbol] = starts[length]++; }
            }
            return new(lengths, codes);
        }

        internal static void ReadLengths(ReadOnlySpan<byte> data, Span<byte> lengths, ref int offset)
        {
            int end = 0;
            while (end < lengths.Length)
            {
                if ((uint)offset >= (uint)data.Length) { throw InvalidTable(); }
                byte run = data[offset++];
                int count = run >> 5;
                if (count == 0)
                {
                    if ((uint)offset >= (uint)data.Length) { throw InvalidTable(); }
                    count = data[offset++];
                }
                if (count == 0 || count > lengths.Length - end) { throw InvalidTable(); }
                lengths.Slice(end, count).Fill((byte)(run & 31));
                end += count;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte Decode(ref WordSwappedBitReader reader) => ByteHuffmanTable.Decode(ref reader, storage);

        private static InvalidDataException InvalidTable() => new("The HuffYUV Huffman code table is invalid.");
    }
}
