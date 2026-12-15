// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Containers.Adts
{
    internal readonly struct AdtsFrameLocation(long offset, int byteLength, long blockIndex, AdtsFrameHeader header)
    {
        // Low 16 bits mirror the ADTS field widths: length (13), protection (1), block count minus one (2).
        private const int LengthShift = 3;
        private const int BlockIndexShift = 16;
        private const int ProtectionFlag = 4;
        private readonly long layout = (blockIndex << BlockIndexShift) | (uint)(byteLength << LengthShift)
            | (header.HasCrc ? ProtectionFlag : 0L) | (uint)(header.RawDataBlockCount - 1);

        public long Offset { get; } = offset;
        public int ByteLength => (int)(layout >> LengthShift) & AdtsFrameHeader.MaximumFrameBytes;
        public bool HasCrc => (layout & ProtectionFlag) != 0;
        public int RawDataBlockCount => ((int)layout & 3) + 1;
        public long SampleOffset => (layout >> BlockIndexShift) * AdtsFrameValidation.SamplesPerFrame;
    }
}
