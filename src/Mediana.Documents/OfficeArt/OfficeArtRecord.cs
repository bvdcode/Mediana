// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.OfficeArt
{
    internal readonly record struct OfficeArtRecord(int Type, int Version, int Instance, ReadOnlyMemory<byte> Data)
    {
        internal Dictionary<int, int> ScalarProperties()
        {
            ReadOnlySpan<byte> data = Data.Span;
            int size = checked(Instance * 6);
            if (size > data.Length) { throw new InvalidDataException("Truncated OfficeArt property table."); }
            Dictionary<int, int> values = [];
            for (int position = 0; position < size; position += 6)
            {
                int id = BinaryPrimitives.ReadUInt16LittleEndian(data[position..]);
                if ((id & 0x8000) == 0)
                { values[id & 0x3fff] = BinaryPrimitives.ReadInt32LittleEndian(data[(position + 2)..]); }
            }
            return values;
        }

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
