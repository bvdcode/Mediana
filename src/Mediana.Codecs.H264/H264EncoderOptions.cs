// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    public record H264EncoderOptions
    {
        /// <summary>Base QP, from 0 through 51. Macroblocks may increase QP to satisfy Baseline syntax and bit limits.</summary>
        public int Quantizer { get; init; } = 26;
        /// <summary>CAVLC uses Constrained Baseline. CABAC uses Main by default and High with adaptive B-picture transforms.</summary>
        public H264EntropyCoding EntropyCoding { get; init; } = H264EntropyCoding.Cavlc;
        /// <summary>Prediction analysis policy. Rate-distortion analysis requires CABAC; quality, compression and cost depend on the content.</summary>
        public H264MacroblockAnalysis MacroblockAnalysis { get; init; } = H264MacroblockAnalysis.Fast;
        /// <summary>In-loop deblocking settings. Null disables filtering.</summary>
        public H264DeblockingOptions? Deblocking { get; init; }
        public int MaximumPacketBytes { get; init; } = int.MaxValue;
        /// <summary>Media-time IDR interval; the first eligible frame starts the next group. Zero makes every frame an IDR.</summary>
        public TimeSpan KeyFrameInterval { get; init; } = TimeSpan.FromSeconds(2);
        /// <summary>Maximum absolute motion displacement in luma pixels, from zero to 64. Zero disables motion refinement. Ranges above one macroblock use hierarchical luma search.</summary>
        public int MotionSearchRange { get; init; } = H264MotionReference.LocalSearchRange;
        /// <summary>Limits luma motion search to full-pixel displacements. This can change compression and decoded quality.</summary>
        public bool IntegerMotionSearch { get; init; }
        public H264RateControlOptions? RateControl { get; init; }
        /// <summary>Encodes Baseline/CAVLC pictures as up to two independent row slices in parallel.
        /// Slice boundaries affect prediction and can change the compressed output.</summary>
        public bool ParallelSliceEncoding { get; init; }
        /// <summary>Distributes the fixed Fast CABAC quantizer across blocks using six future frames.
        /// Delays output and retains those frames until encoding or completion. Requires a positive IDR interval.</summary>
        public bool TemporalQuantization { get; init; }
        /// <summary>Enables bidirectional prediction for eligible frame pairs with fixed-quantizer Fast CABAC.</summary>
        public H264BidirectionalEncodingOptions? BidirectionalPrediction { get; init; }

        internal bool UsesReconstructedSkipReference => Deblocking is not null || TemporalQuantization;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegative(Quantizer);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(Quantizer, 51);
            switch (EntropyCoding)
            {
                case H264EntropyCoding.Cavlc:
                case H264EntropyCoding.Cabac:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(EntropyCoding));
            }
            switch (MacroblockAnalysis)
            {
                case H264MacroblockAnalysis.Fast:
                    break;
                case H264MacroblockAnalysis.RateDistortion:
                    if (EntropyCoding != H264EntropyCoding.Cabac)
                    {
                        throw new NotSupportedException("Rate-distortion macroblock analysis requires CABAC entropy coding.");
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(MacroblockAnalysis));
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(MaximumPacketBytes, 8);
            ArgumentOutOfRangeException.ThrowIfLessThan(KeyFrameInterval, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfNegative(MotionSearchRange);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MotionSearchRange, 64);
            if (TemporalQuantization && (EntropyCoding != H264EntropyCoding.Cabac ||
                MacroblockAnalysis != H264MacroblockAnalysis.Fast || RateControl is not null || KeyFrameInterval == TimeSpan.Zero))
            {
                throw new NotSupportedException("Temporal quantization requires fixed-quantizer Fast CABAC with a positive IDR interval.");
            }
            if (ParallelSliceEncoding && EntropyCoding != H264EntropyCoding.Cavlc)
            {
                throw new NotSupportedException("Parallel slice encoding requires Baseline/CAVLC.");
            }
            if (BidirectionalPrediction is H264BidirectionalEncodingOptions bidirectional)
            {
                if (EntropyCoding != H264EntropyCoding.Cabac || MacroblockAnalysis != H264MacroblockAnalysis.Fast ||
                    RateControl is not null || KeyFrameInterval == TimeSpan.Zero)
                {
                    throw new NotSupportedException("Bidirectional prediction requires fixed-quantizer Fast CABAC with a positive IDR interval.");
                }
                bidirectional.Validate();
            }
            RateControl?.Validate();
            Deblocking?.Validate();
        }
    }
}
