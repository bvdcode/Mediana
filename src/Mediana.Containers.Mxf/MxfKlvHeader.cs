// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.Mxf
{
    internal readonly record struct MxfKlvHeader(ulong Registry, uint Category, uint Item, long Offset, long Size)
    {
        internal const int MinimumHeaderBytes = 17;
        internal const int TypicalHeaderBytes = 20;
        private const ulong Partition = 0x060e2b3402050100;
        private const ulong LocalSet = 0x060e2b3402530100;

        internal long End => Offset + Size;
        internal bool IsContainerItem => Category == 0x0d010301;
        internal bool IsEssence => Registry == 0x060e2b3401020100 && IsContainerItem;
        internal bool IsIndex => Registry == LocalSet && Category == 0x0d010201 && Item == 0x01100100;
        internal bool IsMetadata => Registry == LocalSet && Category == 0x0d010101 && (Item & 0xffff00ff) == 0x01010000;
        internal bool IsPrimer => Registry == Partition && Category == 0x0d010201 && Item == 0x01050100;
        internal bool IsPartition => Registry == Partition && Category == 0x0d010201 &&
            (Item & 0xffff00ff) is 0x01020000 or 0x01030000 or 0x01040000;
        internal bool IsHeader => IsPartition && (Item >> 16) == 0x0102 && (byte)(Item >> 8) is >= 1 and <= 4;
        internal bool IsBody => IsPartition && (Item >> 16) == 0x0103;
        internal bool IsFooter => IsPartition && (Item >> 16) == 0x0104;
        internal bool IsClosed => (byte)(Item >> 8) is 2 or 4;

        internal static int HeaderSize(byte first)
        {
            if (first < 128) { return MinimumHeaderBytes; }
            int width = first & 127;
            if (width is 0 or > 8) { throw new InvalidDataException("Invalid MXF BER length."); }
            return MinimumHeaderBytes + width;
        }

        internal MxfKlvHeader WithValue(ReadOnlySpan<byte> header, long position, long limit)
        {
            ulong size = header[16];
            if (size >= 128)
            {
                size = 0;
                foreach (byte octet in header[MinimumHeaderBytes..])
                {
                    size = (size << 8) | octet;
                }
            }
            long offset = position + header.Length;
            if (size > (ulong)(limit - offset))
            {
                throw new InvalidDataException("The MXF KLV value exceeds its enclosing range.");
            }
            return this with { Offset = offset, Size = (long)size };
        }

        internal MxfExtent Essence(uint number)
        {
            if (!IsEssence || Item != number)
            {
                throw new InvalidDataException("The MXF index does not point to the expected essence element.");
            }
            return new(Offset, Size);
        }

        internal static MxfKlvHeader ReadKey(ReadOnlySpan<byte> key) => new(
            BinaryPrimitives.ReadUInt64BigEndian(key) & 0xffffffffffffff00,
            BinaryPrimitives.ReadUInt32BigEndian(key[8..]),
            BinaryPrimitives.ReadUInt32BigEndian(key[12..]), 0, 0);
    }
}
