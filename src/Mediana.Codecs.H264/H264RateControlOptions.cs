// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    /// <summary>Constrained variable packet rate without filler or HRD timing messages.</summary>
    public record H264RateControlOptions
    {
        public int BitRate { get; init; } = 2000000;
        public TimeSpan BufferDuration { get; init; } = TimeSpan.FromSeconds(2);

        internal void Validate() => GetBufferBits(BitRate);

        internal int GetBufferBits(int bitsPerSecond)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bitsPerSecond);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitsPerSecond, H264EncoderConfiguration.MaximumBitsPerSecond);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BufferDuration, TimeSpan.Zero);
            Int128 bits = (Int128)bitsPerSecond * BufferDuration.Ticks / TimeSpan.TicksPerSecond;
            if (bits < 64 || bits > H264EncoderConfiguration.MaximumCpbBits)
            {
                throw new ArgumentOutOfRangeException(nameof(BufferDuration), "The H.264 packet buffer must contain 64 through 62500000 bits.");
            }
            return (int)bits;
        }
    }
}
