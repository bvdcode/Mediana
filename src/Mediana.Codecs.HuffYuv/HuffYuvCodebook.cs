// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvCodebook
    {
        internal const int Symbols = 256;
        private const int PrefixBits = 10;
        private const int MaximumLength = 31;
        private readonly short[] prefix = new short[1 << PrefixBits];
        private readonly short[] tree = new short[2 * Symbols];

        internal HuffYuvCodebook(ReadOnlySpan<byte> lengths, ReadOnlySpan<uint> codes)
        {
            int nodes = 1;
            for (int symbol = 0; symbol < Symbols; symbol++)
            {
                int length = lengths[symbol];
                if (length == 0) { continue; }
                uint code = codes[symbol];
                int node = 0;
                for (int bit = length - 1; bit >= 0; bit--)
                {
                    int branch = 2 * node + (int)((code >> bit) & 1);
                    short child = tree[branch];
                    if (bit == 0)
                    {
                        if (child != 0) { throw InvalidTable(); }
                        tree[branch] = (short)~symbol;
                    }
                    else
                    {
                        if (child < 0) { throw InvalidTable(); }
                        if (child == 0)
                        {
                            if (nodes == Symbols) { throw InvalidTable(); }
                            child = (short)nodes++;
                            tree[branch] = child;
                        }
                        node = child;
                    }
                }
            }
            if (tree.AsSpan(0, 2 * nodes).Contains((short)0)) { throw InvalidTable(); }

            for (int i = 0; i < prefix.Length; i++)
            {
                int node = 0;
                for (int depth = 1; depth <= PrefixBits; depth++)
                {
                    node = tree[2 * node + ((i >> (PrefixBits - depth)) & 1)];
                    if (node >= 0) { continue; }
                    prefix[i] = (short)((depth << 8) | ~node);
                    break;
                }
                if (node >= 0) { prefix[i] = (short)~node; }
            }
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
        internal byte Decode(ref HuffYuvBitReader reader)
        {
            int entry = prefix[reader.Peek(PrefixBits)];
            if (entry >= 0)
            {
                reader.Skip(entry >> 8);
                return (byte)entry;
            }
            reader.Skip(PrefixBits);
            int node = ~entry;
            do
            {
                node = tree[2 * node + reader.ReadBit()];
            }
            while (node >= 0);
            return (byte)~node;
        }

        private static InvalidDataException InvalidTable() => new("The HuffYUV Huffman code table is invalid.");
    }
}
