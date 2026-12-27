// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264MotionSearch
    {
        private static bool TryCopyExactMatch(H264SourceMacroblock input, H264MotionSearch search,
            int predictedX, int predictedY, Span<byte> prediction, out int estimatedVectorBits)
        {
            estimatedVectorBits = search.bestVectorBits;
            if (search.best != 0 || predictedX != 0 || predictedY != 0)
            {
                return false;
            }

            input.Samples.CopyTo(prediction);
            return true;
        }

        private static bool TryRetainLumaPredictor<TAnalysis>(H264MotionSearch search, bool lumaFirst,
            H264MotionReference? interpolation, int range, int quantizer, out int motionX, out int motionY,
            out int difference, out int estimatedVectorBits)
            where TAnalysis : struct, IH264MacroblockAnalysisStrategy
        {
            motionX = 0;
            motionY = 0;
            difference = 0;
            estimatedVectorBits = 0;
            if (!lumaFirst || TAnalysis.Enabled || interpolation is null ||
                range <= 0 || range > H264MotionReference.LocalSearchRange ||
                quantizer < PredictorMinimumQuantizer || quantizer > PredictorMaximumQuantizer)
            {
                return false;
            }

            H264MotionSearch candidate = search;
            if (!candidate.TryRetainPredictor(interpolation, range, quantizer))
            {
                return false;
            }

            motionX = candidate.motionX;
            motionY = candidate.motionY;
            difference = candidate.best;
            estimatedVectorBits = candidate.bestVectorBits;
            return true;
        }

        private static bool TryUseConstantRegion<TAnalysis>(H264MotionSearch search, H264MotionReference? wideReference,
            H264Picture reference, int x, int y, int range, int predictedX, int predictedY, Span<byte> prediction,
            out int estimatedVectorBits)
            where TAnalysis : struct, IH264MacroblockAnalysisStrategy
        {
            estimatedVectorBits = 0;
            if (wideReference is not null || TAnalysis.Enabled || range == 0 || predictedX != 0 || predictedY != 0 ||
                !H264ConstantRegion.TryReadExtendedBlock(reference, 0, x, y, 16, 3, out byte luma) ||
                !H264ConstantRegion.TryReadExtendedBlock(reference, 1, x / 2, y / 2, 8, 1, out byte blue) ||
                !H264ConstantRegion.TryReadExtendedBlock(reference, 2, x / 2, y / 2, 8, 1, out byte red))
            {
                return false;
            }

            prediction[..256].Fill(luma);
            prediction.Slice(256, 64).Fill(blue);
            prediction.Slice(320, 64).Fill(red);
            estimatedVectorBits = search.bestVectorBits;
            return true;
        }
    }
}
