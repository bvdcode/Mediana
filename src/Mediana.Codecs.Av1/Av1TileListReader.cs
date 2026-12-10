// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.Av1
{
    internal ref struct Av1TileListReader
    {
        internal const int MaximumAnchors = 128;
        private const int MaximumTiles = 512;
        private const int ListHeaderBytes = 4;
        private const int EntryHeaderBytes = 5;
        private ReadOnlySpan<byte> remaining;

        internal Av1TileListReader(ReadOnlySpan<byte> encoded)
        {
            if (encoded.Length < ListHeaderBytes)
            {
                throw new InvalidDataException("The AV1 tile-list header is truncated.");
            }
            Columns = encoded[0] + 1;
            Rows = encoded[1] + 1;
            Count = BinaryPrimitives.ReadUInt16BigEndian(encoded[2..]) + 1;
            if (Count > MaximumTiles || Count > Columns * Rows)
            {
                throw new InvalidDataException("The AV1 tile count exceeds the output tile grid or syntax limit.");
            }
            remaining = encoded[ListHeaderBytes..];
        }

        internal int Columns { get; }
        internal int Rows { get; }
        internal int Count { get; }

        internal Av1TileListEntry ReadTile(out ReadOnlySpan<byte> codedTile)
        {
            if (remaining.Length < EntryHeaderBytes)
            {
                throw new InvalidDataException("The AV1 tile-list entry is truncated.");
            }
            Av1TileListEntry entry = new(remaining[0], remaining[1], remaining[2]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(remaining[3..]) + 1;
            remaining = remaining[EntryHeaderBytes..];
            if (entry.Anchor >= MaximumAnchors || length > remaining.Length)
            {
                throw new InvalidDataException("The AV1 tile-list entry has an invalid anchor or payload extent.");
            }
            codedTile = remaining[..length];
            remaining = remaining[length..];
            return entry;
        }

        internal readonly void Finish()
        {
            if (!remaining.IsEmpty)
            {
                throw new InvalidDataException("The AV1 tile-list OBU contains bytes after its declared entries.");
            }
        }
    }
}
