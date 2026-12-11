// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileEncoder
    {
        private Av1InterBlockDecision ChooseInter(int row, int column, scoped ReadOnlySpan<byte> samples, int intraCost,
            scoped Span<byte> prediction)
        {
            if (referencePixels.IsEmpty) { return default; }
            Span<Av1MotionCandidate> storage = stackalloc Av1MotionCandidate[Av1MotionCandidates.Capacity];
            Av1FrameHeader header = default(Av1FrameHeader) with { Geometry = sequence, FrameType = Av1FrameType.Inter };
            Av1TileBounds bounds = new(0, sequence.MiRows, 0, sequence.MiColumns);
            Av1MotionCandidates candidates = new(storage, motionBlocks, sequence, header, bounds, null, row, column, BlockSide, BlockSide, 1);
            candidates.Build();
            Av1MotionCandidate nearest = candidates[0];
            Av1EncoderMotionPredictors predictors = new(nearest, candidates.Count > 1 ? candidates[1] : default);
            Av1MotionBlock motion = Av1EncoderMotionSearch.Select(samples, referencePixels, sequence, column * 4, row * 4,
                predictors, acStep, intraCost, prediction);
            int index = motion.Mode == Av1EncoderMotionSearch.NearMode ? 1 : 0;
            int drl = candidates.Count > index + 1 ? candidates.DrlContext(index) : -1;
            return new(motion, nearest, candidates.NewContext, candidates.ZeroContext, candidates.ReferenceContext, drl);
        }

        private void WriteInterMode(int row, int column, Av1InterBlockDecision decision)
        {
            bool above = row > 0;
            bool left = column > 0;
            int offset = row * sequence.MiColumns + column;
            bool aboveIntra = above && motionBlocks[offset - sequence.MiColumns].Reference == 0;
            bool leftIntra = left && motionBlocks[offset - 1].Reference == 0;
            int context = Av1InterContexts.IsInter(above, left, aboveIntra, leftIntra);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.IsInterOffset + context * 3, 3), decision.IsInter ? 1 : 0);
            if (decision.IsInter)
            {
                int lastReferenceContext = above && !aboveIntra || left && !leftIntra ? 2 : 1;
                int referenceOffset = Av1DefaultCdfs.SingleRefOffset + lastReferenceContext * 18;
                symbols.WriteSymbol(probabilities.Slice(referenceOffset, 3), 0);
                symbols.WriteSymbol(probabilities.Slice(referenceOffset + 2 * 3, 3), 0);
                symbols.WriteSymbol(probabilities.Slice(referenceOffset + 3 * 3, 3), 0);
                WriteInterVector(decision);
            }
            for (int y = 0; y < BlockSide; y++)
            {
                motionBlocks.Slice(offset + y * sequence.MiColumns, BlockSide).Fill(decision.Motion);
            }
        }

        private void WriteInterVector(Av1InterBlockDecision decision)
        {
            int mode = decision.Motion.Mode;
            bool isNew = mode == Av1EncoderMotionSearch.NewMode;
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.NewMvOffset + decision.NewContext * 3, 3), isNew ? 0 : 1);
            if (!isNew)
            {
                bool global = mode == Av1EncoderMotionSearch.GlobalMode;
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.ZeroMvOffset + decision.ZeroContext * 3, 3), global ? 0 : 1);
                if (!global)
                {
                    bool near = mode == Av1EncoderMotionSearch.NearMode;
                    symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.RefMvOffset + decision.ReferenceContext * 3, 3), near ? 1 : 0);
                    if (near) { WriteFirstDynamicReference(decision.DrlContext); }
                }
                return;
            }
            WriteFirstDynamicReference(decision.DrlContext);
            int deltaY = decision.Motion.Row - decision.Predictor.Row;
            int deltaX = decision.Motion.Column - decision.Predictor.Column;
            int joint = (deltaY == 0 ? 0 : 2) + (deltaX == 0 ? 0 : 1);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvJointOffset, 5), joint);
            if (deltaY != 0) { WriteMotionComponent(deltaY, 0); }
            if (deltaX != 0) { WriteMotionComponent(deltaX, 1); }
        }

        private void WriteFirstDynamicReference(int context)
        {
            if (context >= 0)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.DrlOffset + context * 3, 3), 0);
            }
        }

        private void WriteMotionComponent(int delta, int component)
        {
            int magnitude = Math.Abs(delta) - 1;
            int @class = magnitude < 16 ? 0 : BitOperations.Log2((uint)magnitude) - 3;
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvSignOffset + component * 3, 3), delta < 0 ? 1 : 0);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvClassOffset + component * 12, 12), @class);
            int fraction = (magnitude >> 1) & 3;
            if (@class == 0)
            {
                int integer = magnitude >> 3;
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvClass0BitOffset + component * 3, 3), integer);
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvClass0FrOffset + (component * 2 + integer) * 5, 5), fraction);
                return;
            }
            int value = (magnitude - (1 << (@class + 3))) >> 3;
            for (int bit = 0; bit < @class; bit++)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvBitOffset + (component * 10 + bit) * 3, 3), (value >> bit) & 1);
            }
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.MvFrOffset + component * 5, 5), fraction);
        }
    }
}
