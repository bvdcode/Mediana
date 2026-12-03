// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.OfficeArt
{
    internal readonly record struct OfficeArtRecord(int Type, int Version, int Instance, ReadOnlyMemory<byte> Data)
    {
        internal static OfficeArtRecord Read(ReadOnlyMemory<byte> source, ref int position)
        {
            if (position < 0 || position > source.Length - 8) { throw new InvalidDataException("Truncated OfficeArt header."); }
            ReadOnlySpan<byte> header = source.Span[position..];
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(header);
            int type = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
            position += 8;
            if (length < 0 || length > source.Length - position) { throw new InvalidDataException("Invalid OfficeArt record length."); }
            ReadOnlyMemory<byte> data = source.Slice(position, length);
            position += length;
            return new(type, flags & 15, flags >> 4, data);
        }
    }
}
