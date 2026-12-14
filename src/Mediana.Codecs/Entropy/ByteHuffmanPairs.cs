// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.Entropy
{
    internal static class ByteHuffmanPairs
    {
        private const int PrefixMask = ByteHuffmanTable.PrefixLength - 1;

        internal static void Build(ReadOnlySpan<short> table, Span<int> pairs)
        {
            for (int prefix = 0; prefix < pairs.Length; prefix++)
            {
                int first = table[prefix];
                if (first < 0)
                {
                    pairs[prefix] = first;
                    continue;
                }
                int firstLength = first >> 8;
                int second = table[(prefix << firstLength) & PrefixMask];
                int combinedLength = firstLength + (second >> 8);
                pairs[prefix] = second >= 0 && combinedLength <= ByteHuffmanTable.PrefixBits
                    ? (2 << 24) | (combinedLength << 16) | ((byte)second << 8) | (byte)first
                    : (1 << 24) | (firstLength << 16) | (byte)first;
            }
        }

        internal static void Decode(ref WordSwappedBitReader reader, scoped ReadOnlySpan<short> table,
            scoped ReadOnlySpan<int> pairs, scoped Span<byte> destination)
        {
            int offset = 0;
            while (offset < destination.Length - 1)
            {
                int entry = pairs[(int)reader.Peek(ByteHuffmanTable.PrefixBits)];
                if (entry < 0)
                {
                    destination[offset++] = ByteHuffmanTable.DecodeLong(ref reader, table, entry);
                    continue;
                }
                reader.Skip((byte)(entry >> 16));
                BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], (ushort)entry);
                offset += entry >> 24;
            }
            if (offset < destination.Length)
            {
                destination[offset] = ByteHuffmanTable.Decode(ref reader, table);
            }
        }
    }
}
