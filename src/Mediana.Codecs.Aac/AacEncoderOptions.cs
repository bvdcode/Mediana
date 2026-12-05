// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Aac
{
    /// <summary>Per-frame raw AAC bit budget without a bit reservoir or constant-rate padding.</summary>
    public record AacEncoderOptions
    {
        public int BitRate { get; init; } = 128000;
        public int MaximumInputSamplesPerChannel { get; init; } = int.MaxValue;

        /// <summary>Reduces a requested bit budget above the AAC-LC frame capacity to the largest representable rate.</summary>
        public bool ClampBitRateToMaximum { get; init; }
        public Action<string>? WarningHandler { get; init; }

        internal AacEncoderOptions Resolve(int sampleRate, int channels, int minimumFrameBits)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BitRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumInputSamplesPerChannel);
            int maximum = checked((int)(6144L * channels * sampleRate / AacEncoder.FrameSamples));
            if (BitRate > maximum && ClampBitRateToMaximum)
            {
                WarningHandler?.Invoke($"AAC at {sampleRate} Hz with {channels} channel(s) supports at most {maximum} bits/s. Using {maximum} instead of {BitRate} bits/s.");
                return this with { BitRate = maximum };
            }
            if (((long)BitRate * AacEncoder.FrameSamples / sampleRate & ~7L) < minimumFrameBits || BitRate > maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(BitRate), "The AAC frame budget must fit the channel syntax and the 6144-bit per-channel buffer limit.");
            }
            return this;
        }
    }
}
