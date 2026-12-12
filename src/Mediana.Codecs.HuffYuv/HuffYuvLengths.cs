// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.HuffYuv
{
    internal static class HuffYuvLengths
    {
        internal const int LengthCount = 32;

        internal static void Read(ReadOnlySpan<byte> data, Span<byte> lengths, ref int offset)
        {
            while (!lengths.IsEmpty)
            {
                byte run = ReadByte(data, ref offset);
                int count = run >> 5;
                if (count == 0)
                {
                    count = ReadByte(data, ref offset);
                }
                lengths = WriteRun(lengths, run, count);
            }
        }

        internal static void Read(ref WordSwappedBitReader reader, scoped Span<byte> lengths)
        {
            while (!lengths.IsEmpty)
            {
                byte run = (byte)reader.Read(8);
                int count = run >> 5;
                if (count == 0)
                {
                    count = (int)reader.Read(8);
                }
                lengths = WriteRun(lengths, run, count);
            }
        }

        internal static void GetCanonicalStarts(ReadOnlySpan<byte> lengths, Span<int> counts, Span<uint> starts)
        {
            counts.Clear();
            foreach (byte length in lengths)
            {
                counts[length]++;
            }
            uint next = 0;
            for (int length = LengthCount - 1; length > 0; length--)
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
        }

        private static Span<byte> WriteRun(Span<byte> lengths, byte run, int count)
        {
            if (count <= 0 || count > lengths.Length)
            {
                throw InvalidTable();
            }
            lengths[..count].Fill((byte)(run & 31));
            return lengths[count..];
        }

        private static byte ReadByte(ReadOnlySpan<byte> data, ref int offset)
        {
            if ((uint)offset >= (uint)data.Length)
            {
                throw InvalidTable();
            }
            return data[offset++];
        }

        private static InvalidDataException InvalidTable() => new("The HuffYUV Huffman code table is invalid.");
    }
}
