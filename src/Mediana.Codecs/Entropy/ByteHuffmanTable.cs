// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Entropy
{
    internal static class ByteHuffmanTable
    {
        internal const int SymbolCount = 256;
        internal const int PrefixBits = 10;
        internal const int PrefixLength = 1 << PrefixBits;
        internal const int StorageLength = PrefixLength + 2 * SymbolCount;

        internal static void Build(ReadOnlySpan<byte> lengths, ReadOnlySpan<uint> codes, Span<short> storage)
        {
            Span<short> prefix = storage[..PrefixLength];
            Span<short> tree = storage[PrefixLength..];
            tree.Clear();
            int nodes = 1;
            for (int symbol = 0; symbol < SymbolCount; symbol++)
            {
                int length = lengths[symbol];
                if (length == 0)
                {
                    continue;
                }
                uint code = codes[symbol];
                int node = 0;
                for (int bit = length - 1; bit > 0; bit--)
                {
                    int branch = 2 * node + (int)((code >> bit) & 1);
                    short child = tree[branch];
                    if (child < 0)
                    {
                        throw InvalidTable();
                    }
                    if (child == 0)
                    {
                        if (nodes == SymbolCount)
                        {
                            throw InvalidTable();
                        }
                        child = (short)nodes++;
                        tree[branch] = child;
                    }
                    if (length - bit == PrefixBits)
                    {
                        prefix[(int)(code >> bit)] = (short)~child;
                    }
                    node = child;
                }
                int leaf = 2 * node + (int)(code & 1);
                if (tree[leaf] != 0)
                {
                    throw InvalidTable();
                }
                tree[leaf] = (short)~symbol;
                if (length <= PrefixBits)
                {
                    int extra = PrefixBits - length;
                    prefix.Slice((int)code << extra, 1 << extra).Fill((short)((length << 8) | symbol));
                }
            }
            if (tree[..(2 * nodes)].Contains((short)0))
            {
                throw InvalidTable();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static byte Decode(ref WordSwappedBitReader reader, scoped ReadOnlySpan<short> storage)
        {
            int entry = storage[(int)reader.Peek(PrefixBits)];
            if (entry >= 0)
            {
                reader.Skip(entry >> 8);
                return (byte)entry;
            }
            return DecodeLong(ref reader, storage, entry);
        }

        internal static byte DecodeLong(ref WordSwappedBitReader reader, scoped ReadOnlySpan<short> storage, int entry)
        {
            reader.Skip(PrefixBits);
            int node = ~entry;
            do
            {
                node = storage[PrefixLength + 2 * node + reader.ReadBit()];
            }
            while (node >= 0);
            return (byte)~node;
        }

        private static InvalidDataException InvalidTable() => new("The Huffman code table is invalid.");
    }
}
