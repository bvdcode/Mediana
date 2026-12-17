// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    /// <summary>A verified fit uses only measured sizes or packet bounds. Estimated means that at least
    /// one segment passed cue screening without packet inspection. SegmentNumber is zero-based on failure.</summary>
    public readonly record struct HlsSegmentSizeCheck(HlsSegmentSizeStatus Status, long MaximumBytes,
        int VerifiedSegments, int EstimatedSegments, int OpenedWindows,
        int? SegmentNumber = null, long? SegmentBytes = null, string? Reason = null)
    {
        public bool GuaranteesFit => Status == HlsSegmentSizeStatus.Verified;
    }
}
