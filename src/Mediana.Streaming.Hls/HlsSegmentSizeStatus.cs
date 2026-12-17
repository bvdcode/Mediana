// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    public enum HlsSegmentSizeStatus
    {
        Unknown,
        Verified,
        Estimated,
        BoundExceedsLimit,
        MeasuredExcess,
        InspectionLimitReached,
        InvalidSegment
    }
}
