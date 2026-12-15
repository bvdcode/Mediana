// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Formats.Jpeg
{
    internal static class JpegMarkers
    {
        internal static byte ReadMarker(ReadOnlySpan<byte> bytes, ref int position, CancellationToken token = default)
        {
            if (position >= bytes.Length || bytes[position++] != 255)
            {
                throw new InvalidDataException("JPEG marker prefix is missing.");
            }
            while (position < bytes.Length && bytes[position] == 255)
            {
                token.ThrowIfCancellationRequested();
                position++;
            }
            if (position >= bytes.Length || bytes[position] == 0)
            {
                throw new InvalidDataException("JPEG marker code is missing or stuffed outside entropy data.");
            }
            return bytes[position++];
        }

        internal static ReadOnlySpan<byte> ReadSegment(ReadOnlySpan<byte> bytes, scoped ref int position)
        {
            if (bytes.Length - position < 2)
            {
                throw new InvalidDataException("JPEG segment length is missing.");
            }
            int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[position..]);
            if (length < 2 || length > bytes.Length - position)
            {
                throw new InvalidDataException("JPEG segment exceeds the encoded input.");
            }
            ReadOnlySpan<byte> segment = bytes.Slice(position + 2, length - 2);
            position += length;
            return segment;
        }
    }
}
