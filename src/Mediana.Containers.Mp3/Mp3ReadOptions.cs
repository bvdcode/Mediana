// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp3
{
    public record Mp3ReadOptions
    {
        public int MaxMetadataBytes { get; init; } = int.MaxValue;
        public int MaxTextBytes { get; init; } = int.MaxValue;
        public int MaxMetadataFrames { get; init; } = int.MaxValue;
        public int MaxPictures { get; init; } = int.MaxValue;
        public int MaxFrameBytes { get; init; } = Mp3FrameHeader.MaximumIndexedFrameBytes;
        public long MaxAudioFrames { get; init; } = long.MaxValue;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTextBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataFrames);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPictures);
            ArgumentOutOfRangeException.ThrowIfLessThan(MaxFrameBytes, 4);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxAudioFrames);
        }
    }
}
