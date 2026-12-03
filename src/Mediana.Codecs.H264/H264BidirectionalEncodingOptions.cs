// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Codecs.H264
{
    /// <summary>Allows one non-reference B picture between predictive anchors in each closed GOP.</summary>
    public record H264BidirectionalEncodingOptions
    {
        /// <summary>Longest frame eligible for reordering. Also bounds the stream's decode time lead.</summary>
        public MediaDuration MaximumFrameDuration { get; init; } = new(1, new(1, 10));
        /// <summary>Adds this value to the base quantizer on B pictures before clipping to the allowed QP range.</summary>
        public int QuantizerOffset { get; init; } = 4;

        /// <summary>Signals High Profile and selects 4×4 or 8×8 luma transforms on non-reference B pictures.</summary>
        public bool AdaptiveLumaTransform { get; init; }

        internal void Validate()
        {
            MaximumFrameDuration.TimeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumFrameDuration.Value);
            ArgumentOutOfRangeException.ThrowIfLessThan(QuantizerOffset, -51);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(QuantizerOffset, 51);
        }
    }
}
