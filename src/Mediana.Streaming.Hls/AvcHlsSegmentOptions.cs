// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    public record AvcHlsSegmentOptions
    {
        /// <summary>The input allocator scope and read limits for the segment.</summary>
        public MediaOpenOptions Input { get; init; } = new();

        /// <summary>Allows a second encoder for independently decodable groups in fixed-quantizer Fast CABAC.
        /// This bounds the total queued and encoder-held input frames. The second encoder shares
        /// a single frame producer, which requires preparation without a geometry change.</summary>
        public int? ParallelVideoFrameCapacity { get; init; }

        /// <summary>Maximum independently decoded and encoded ranges within one segment.
        /// Requires at least two ranges and enables indexed processing for aligned closed GOPs
        /// with stable codec configuration. Both read limits and the input memory budget apply across
        /// all decoders. When a frame capacity is supplied, it also limits the number of groups.</summary>
        public int? ParallelVideoGroupLimit { get; init; }
    }
}
