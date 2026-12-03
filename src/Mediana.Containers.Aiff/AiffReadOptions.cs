// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Aiff
{
    public record AiffReadOptions
    {
        public int SamplesPerPacket { get; init; } = 4096;
        public int MaxCommonBytes { get; init; } = int.MaxValue;
        public int MaxChunks { get; init; } = int.MaxValue;
        public long MaxMetadataBytes { get; init; } = long.MaxValue;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SamplesPerPacket);
            ArgumentOutOfRangeException.ThrowIfLessThan(MaxCommonBytes, 24);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxChunks);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataBytes);
        }
    }
}
