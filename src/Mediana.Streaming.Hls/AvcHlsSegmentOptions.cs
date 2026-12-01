// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Hls
{
    public record AvcHlsSegmentOptions
    {
        /// <summary>The input allocator scope and read limits for the segment.</summary>
        public MediaOpenOptions Input { get; init; } = new();

        /// <summary>Allows a second encoder for independently decodable groups in fixed-quantizer Fast CABAC.
        /// This bounds the total queued and encoder-held input frames. Geometry-changing preparation uses
        /// the single-encoder pipeline. Null selects the ordinary pipeline.</summary>
        public int? ParallelVideoFrameCapacity { get; init; }
    }
}
