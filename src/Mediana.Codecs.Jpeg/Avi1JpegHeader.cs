// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.Jpeg
{
    internal readonly record struct Avi1JpegHeader(int FieldNumber, int EncodedLength, int PaddedLength)
    {
        internal static Avi1JpegHeader? Read(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 10 || BinaryPrimitives.ReadUInt32BigEndian(bytes) != 0xffd8ffe0 ||
                !bytes[6..].StartsWith("AVI1"u8))
            {
                return null;
            }

            int markerLength = BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);
            if (markerLength is not (14 or 16) || bytes.Length < 4 + markerLength || bytes[10] > 2)
            {
                throw new InvalidDataException("The AVI1 Motion JPEG APP0 header is invalid.");
            }
            int fieldNumber = bytes[10];
            if (markerLength == 14)
            {
                return new(fieldNumber, 0, 0);
            }

            uint paddedLength = BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]);
            uint encodedLength = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
            if (bytes[11] != 0 || paddedLength > int.MaxValue ||
                encodedLength > paddedLength || encodedLength < 4 + markerLength + 2)
            {
                throw new InvalidDataException("The AVI1 Motion JPEG field lengths are invalid.");
            }
            return new(fieldNumber, (int)encodedLength, (int)paddedLength);
        }

        internal ReadOnlyMemory<byte> GetJpeg(ReadOnlyMemory<byte> packet)
        {
            if (PaddedLength == 0)
            {
                return packet;
            }
            if (PaddedLength > packet.Length ||
                packet.Span[EncodedLength..PaddedLength].ContainsAnyExcept((byte)255))
            {
                throw new InvalidDataException("The AVI1 Motion JPEG field extent or padding is invalid.");
            }
            return packet[..EncodedLength];
        }

        internal int GetNextOffset(ReadOnlySpan<byte> packet, int consumed)
        {
            if (EncodedLength != 0)
            {
                if (consumed != EncodedLength)
                {
                    throw new InvalidDataException("The AVI1 Motion JPEG EOI does not match its declared field length.");
                }
                return PaddedLength;
            }

            ReadOnlySpan<byte> tail = packet[consumed..];
            int nextMarker = tail.IndexOfAnyExcept((byte)255);
            if (nextMarker < 0)
            {
                return packet.Length;
            }
            if (nextMarker > 0 && tail[nextMarker] == 216)
            {
                return consumed + nextMarker - 1;
            }
            throw new InvalidDataException("AVI1 Motion JPEG has invalid bytes after EOI.");
        }
    }
}
