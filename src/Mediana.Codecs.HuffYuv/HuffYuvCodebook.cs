// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvCodebook
    {
        internal const int Symbols = ByteHuffmanTable.SymbolCount;
        private readonly short[] storage = new short[ByteHuffmanTable.StorageLength];

        private HuffYuvCodebook() { }

        internal HuffYuvCodebook(ReadOnlySpan<byte> lengths, ReadOnlySpan<uint> codes)
        {
            ByteHuffmanTable.Build(lengths, codes, storage);
        }

        internal static HuffYuvCodebook Read(ReadOnlySpan<byte> data, ref int offset)
        {
            Span<byte> lengths = stackalloc byte[Symbols];
            HuffYuvLengths.Read(data, lengths, ref offset);
            HuffYuvCodebook table = new();
            table.Build(lengths);
            return table;
        }

        internal void ReadPictureTable(ref WordSwappedBitReader reader)
        {
            Span<byte> lengths = stackalloc byte[Symbols];
            HuffYuvLengths.Read(ref reader, lengths);
            Build(lengths);
        }

        private void Build(ReadOnlySpan<byte> lengths)
        {
            Span<int> counts = stackalloc int[HuffYuvLengths.LengthCount];
            Span<uint> starts = stackalloc uint[HuffYuvLengths.LengthCount];
            HuffYuvLengths.GetCanonicalStarts(lengths, counts, starts);
            Span<uint> codes = stackalloc uint[Symbols];
            for (int symbol = 0; symbol < Symbols; symbol++)
            {
                int length = lengths[symbol];
                if (length != 0) { codes[symbol] = starts[length]++; }
            }
            ByteHuffmanTable.Build(lengths, codes, storage);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte Decode(ref WordSwappedBitReader reader) => ByteHuffmanTable.Decode(ref reader, storage);

    }
}
