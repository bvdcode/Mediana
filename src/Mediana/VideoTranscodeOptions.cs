// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Processing;

namespace Mediana
{
    public record VideoTranscodeOptions : VideoPreparationOptions
    {
        public int? StreamIndex { get; init; }
        /// <summary>Explicitly omit audio tracks. Without this choice, an audio-bearing input is rejected.</summary>
        public bool OmitAudio { get; init; }
        /// <summary>Overlap decoding and encoding with bounded queues for two video frames and eight encoded packets.</summary>
        public bool BufferPreparedFrames { get; init; }
        /// <summary>Allows a second encoder for independently decodable groups and bounds the total queued and
        /// encoder-held input frames. Requires a supporting encoder, such as fixed-quantizer Fast CABAC.
        /// Geometry-changing preparation uses a single encoder. Retained input frames count against Input.BufferBudgetBytes.</summary>
        public int? ParallelVideoFrameCapacity { get; init; }
        public MediaOpenOptions Input { get; init; } = new();
    }
}
