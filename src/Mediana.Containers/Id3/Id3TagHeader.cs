// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Id3
{
    internal readonly record struct Id3TagHeader(int Version, int Flags, int BodyBytes)
    {
        public const int HeaderBytes = 10;
        public int EncodedBytes => HeaderBytes + BodyBytes + (HasFooter ? HeaderBytes : 0);
        public bool HasFooter => Version == 4 && (Flags & 0x10) != 0;

        public static bool HasSignature(ReadOnlySpan<byte> data) => data.StartsWith("ID3"u8);

        public static Id3TagHeader Read(ReadOnlySpan<byte> data, long maximumBytes)
        {
            if (data.Length != HeaderBytes || !HasSignature(data) || data[4] == 255)
            {
                throw new InvalidDataException("The ID3 header is invalid.");
            }
            int version = data[3];
            if (version is not (3 or 4) || data[4] != 0)
            {
                throw new NotSupportedException("Only ID3v2.3.0 and ID3v2.4.0 are supported.");
            }
            int flags = data[5];
            int allowed = version switch
            {
                3 => 0xe0,
                4 => 0xf0,
                _ => throw new InvalidOperationException()
            };
            if ((flags & ~allowed) != 0)
            {
                throw new InvalidDataException("The ID3 header uses reserved flags.");
            }
            int length = Id3Binary.ReadSynchsafe(data[6..]);
            Id3TagHeader header = new(version, flags, length);
            if (header.EncodedBytes > maximumBytes)
            {
                throw new NotSupportedException("The ID3 tag exceeds its configured byte limit.");
            }
            return header;
        }

        public static void ValidateFooter(ReadOnlySpan<byte> header, ReadOnlySpan<byte> footer)
        {
            if (!footer.StartsWith("3DI"u8) || !header[3..].SequenceEqual(footer[3..]))
            {
                throw new InvalidDataException("The ID3 footer disagrees with its header.");
            }
        }
    }
}
