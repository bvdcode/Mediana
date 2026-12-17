// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    /// <summary>Complete transport rates in bits per second. Measured segments use the byte counts
    /// of successful writes. A presentation shorter than half TARGETDURATION has no RFC peak.</summary>
    public readonly record struct HlsVodBandwidth(long Peak, long Average, int MeasuredSegments, int SegmentCount,
        bool HasPeakWindow)
    {
        public bool IsExact => MeasuredSegments == SegmentCount && HasPeakWindow;
    }
}
