// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.Mxf
{
    internal readonly record struct MxfPartitionPack(long Offset, long Previous, long Footer, ulong HeaderBytes,
        uint Index, ulong BodyOffset, uint Body, byte Pattern, byte Package)
    {
        internal const int PrefixBytes = 80;

        internal static MxfPartitionPack Read(ReadOnlySpan<byte> pack) => new(
            BinaryPrimitives.ReadInt64BigEndian(pack[8..]),
            BinaryPrimitives.ReadInt64BigEndian(pack[16..]),
            BinaryPrimitives.ReadInt64BigEndian(pack[24..]),
            BinaryPrimitives.ReadUInt64BigEndian(pack[32..]),
            BinaryPrimitives.ReadUInt32BigEndian(pack[48..]),
            BinaryPrimitives.ReadUInt64BigEndian(pack[52..]),
            BinaryPrimitives.ReadUInt32BigEndian(pack[60..]), pack[76], pack[77]);

        internal bool IsAtom => Pattern == 0x10;
        internal bool IsOp1a => Pattern == 1 && Package == 1;
        internal bool HasBodyStart => Body != 0 && BodyOffset == 0;
        internal bool HasIndexFooter(long start, long end) =>
            Footer >= start && Footer <= end - MxfKlvHeader.MinimumHeaderBytes - PrefixBytes;
    }
}
