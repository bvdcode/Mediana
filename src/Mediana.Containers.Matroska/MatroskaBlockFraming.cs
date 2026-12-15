// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;

namespace Mediana.Containers.Matroska
{
    internal readonly struct MatroskaBlockFraming(int maximumHeaderBytes, int maximumFrameBytes, MediaValidationMode validationMode)
    {
        public const int MaximumUnlacedHeaderBytes = 8 + 3;
        private readonly int groupReservedFlags = validationMode.AllowsRecovery() ? 0x70 : 0xF0;
        public int MaximumHeaderBytes { get; } = maximumHeaderBytes;
        public int MaximumFrameBytes { get; } = maximumFrameBytes;

        public bool TryReadSingleFrame(EbmlElement block, ReadOnlySpan<byte> prefix, out MatroskaBlockHeader header)
        {
            header = default;
            if (prefix.IsEmpty)
            {
                return false;
            }
            int width = EbmlInteger.GetWidth(prefix[0]);
            int bytes = width + 3;
            if (width > 8 || bytes > prefix.Length || bytes > block.DataSize || (prefix[bytes - 1] & 6) != 0)
            {
                return false;
            }
            if (bytes > MaximumHeaderBytes)
            {
                throw new NotSupportedException("The Matroska block header exceeds the configured byte limit.");
            }
            EbmlVint track = EbmlInteger.ReadVint(prefix);
            byte flags = prefix[bytes - 1];
            bool simple = block.Id == 0xA3;
            ValidateHeader(track.Value, flags, simple);
            long offset = block.DataOffset + bytes;
            ValidateLength(block.EndOffset!.Value - offset);
            header = new(track.Value, BinaryPrimitives.ReadInt16BigEndian(prefix[width..]), flags,
                MatroskaLacingMode.None, 1, offset, simple);
            return true;
        }

        public void ValidateHeader(ulong trackNumber, byte flags, bool simple)
        {
            if (trackNumber == 0)
            {
                throw new InvalidDataException("A Matroska block track number cannot be zero.");
            }
            int reservedMask = simple ? 0x70 : groupReservedFlags;
            if ((flags & reservedMask) != 0)
            {
                throw new InvalidDataException("Reserved Matroska block flag bits must be zero.");
            }
        }

        public void ValidateLength(long length)
        {
            if (length < 0)
            {
                throw new InvalidDataException("A Matroska lace frame has a negative size or exceeds the block.");
            }
            if (length > MaximumFrameBytes)
            {
                throw new NotSupportedException("A Matroska frame exceeds the configured byte limit.");
            }
        }
    }
}
