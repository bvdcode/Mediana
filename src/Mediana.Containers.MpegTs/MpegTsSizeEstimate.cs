// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.MpegTs
{
    /// <summary>A bound for successful output. Null means the packet sizes or clocks are not known.
    /// An upper bound above a limit does not prove that the actual output exceeds it.</summary>
    public readonly record struct MpegTsSizeEstimate
    {
        public MpegTsSizeEstimate(long maximumBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
            MaximumBytes = maximumBytes;
        }

        public long? MaximumBytes { get; }

        public bool GuaranteesFit(long byteLimit)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(byteLimit);
            return MaximumBytes <= byteLimit;
        }
    }
}
