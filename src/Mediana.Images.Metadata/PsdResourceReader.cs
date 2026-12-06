// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Images.Metadata
{
    internal ref struct PsdResourceReader
    {
        private ImageMetadataCursor resources;
        internal const int SignatureLength = 6;
        internal const int LegacyThumbnail = 1033;
        internal const int Thumbnail = 1036;

        internal PsdResourceReader(ReadOnlyMemory<byte> encoded)
        {
            if (!CanRead(encoded.Span)) { throw new InvalidDataException("Invalid PSD signature or version."); }
            ImageMetadataCursor cursor = new(encoded);
            cursor.Take(4);
            Version = cursor.Word();
            if (cursor.Take(6).Span.ContainsAnyExcept((byte)0)) { throw new InvalidDataException("PSD reserved header bytes must be zero."); }
            Channels = cursor.Word();
            Height = cursor.Dword();
            Width = cursor.Dword();
            Depth = cursor.Word();
            Mode = cursor.Word();
            int maximum = Version == 1 ? 30000 : 300000;
            if (Channels is < 1 or > 56 || Width == 0 || Height == 0 || Width > maximum || Height > maximum
                || Depth is not (1 or 8 or 16 or 32) || Mode is not (0 or 1 or 2 or 3 or 4 or 7 or 8 or 9))
            { throw new InvalidDataException("Invalid PSD dimensions, depth, channel count or color mode."); }
            cursor.Take(cursor.Dword());
            resources = new(cursor.Take(cursor.Dword()));
            ulong layerBytes = Version == 1 ? cursor.Dword() : BinaryPrimitives.ReadUInt64BigEndian(cursor.Take(8).Span);
            cursor.Take(layerBytes);
            Compression = cursor.Word();
            if (Compression > 3) { throw new InvalidDataException("Invalid PSD image compression method."); }
        }

        internal int Version { get; }
        internal int Channels { get; }
        internal uint Width { get; }
        internal uint Height { get; }
        internal int Depth { get; }
        internal int Mode { get; }
        internal int Compression { get; }
        internal bool HasResource => resources.Remaining != 0;

        internal static bool CanRead(ReadOnlySpan<byte> prefix) => prefix.StartsWith("8BPS"u8)
            && prefix.Length >= SignatureLength && BinaryPrimitives.ReadUInt16BigEndian(prefix[4..]) is 1 or 2;

        internal (int Id, ReadOnlyMemory<byte> Name, ReadOnlyMemory<byte> Payload) ReadResource()
        {
            if (!resources.Take(4).Span.SequenceEqual("8BIM"u8)) { throw new InvalidDataException("Invalid PSD image resource signature."); }
            int id = resources.Word(), nameLength = resources.Byte();
            ReadOnlyMemory<byte> name = resources.Take((uint)nameLength);
            if ((nameLength & 1) == 0) { resources.Take(1); }
            uint length = resources.Dword();
            ReadOnlyMemory<byte> payload = resources.Take(length);
            if ((length & 1) != 0) { resources.Take(1); }
            return (id, name, payload);
        }
    }
}
