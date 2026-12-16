// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    /// <summary>Index-only screening for one transport segment. The maximum assumes declared
    /// packet cadence and local interleaving at the cuts. Individual packet times, lengths and codec boundaries are not verified.
    /// Use HlsDeferredVodPlan.EstimateSizeAsync for a verified output bound.</summary>
    public readonly record struct HlsCueSizeEstimate(int Number, long? SourceWindowBytes, long? EstimatedMaximumBytes)
    {
        /// <summary>Flags a projected overrun or an unknown estimate for closer inspection.
        /// A negative result is not a guarantee that the segment will fit.</summary>
        public bool MayExceed(long byteLimit)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(byteLimit);
            return EstimatedMaximumBytes is not long bytes || bytes > byteLimit;
        }
    }
}
