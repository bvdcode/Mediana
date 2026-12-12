// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.UtVideo
{
    internal static class UtVideoHuffman
    {
        private const byte Unused = 255;
        private const int MaximumLength = 32;

        internal static int Build(ReadOnlySpan<byte> encoded, Span<short> table)
        {
            Span<byte> lengths = stackalloc byte[ByteHuffmanTable.SymbolCount];
            Span<int> counts = stackalloc int[MaximumLength + 1];
            counts.Clear();
            int constant = -1;
            int coded = 0;
            for (int symbol = 0; symbol < lengths.Length; symbol++)
            {
                byte length = encoded[symbol];
                switch (length)
                {
                    case Unused:
                        lengths[symbol] = 0;
                        break;
                    case 0 when constant < 0:
                        constant = symbol;
                        lengths[symbol] = 0;
                        break;
                    case >= 1 and <= MaximumLength:
                        lengths[symbol] = length;
                        counts[length]++;
                        coded++;
                        break;
                    default:
                        throw InvalidTable();
                }
            }
            if (constant >= 0)
            {
                return coded == 0 ? constant : throw InvalidTable();
            }
            Span<uint> starts = stackalloc uint[MaximumLength + 1];
            uint next = 0;
            for (int length = MaximumLength; length > 0; length--)
            {
                starts[length] = next;
                next += (uint)counts[length];
                if ((next & 1) != 0)
                {
                    throw InvalidTable();
                }
                next >>= 1;
            }
            if (next != 1)
            {
                throw InvalidTable();
            }
            Span<uint> codes = stackalloc uint[ByteHuffmanTable.SymbolCount];
            for (int symbol = lengths.Length - 1; symbol >= 0; symbol--)
            {
                byte length = lengths[symbol];
                if (length != 0)
                {
                    codes[symbol] = starts[length]++;
                }
            }
            ByteHuffmanTable.Build(lengths, codes, table);
            return -1;
        }

        private static InvalidDataException InvalidTable() => new("The Ut Video Huffman lengths are invalid.");
    }
}
