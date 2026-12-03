// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static partial class H264BidirectionalEncoder
    {
        private const int SingleListSyntaxBits = 2;
        private const int MinimumVectorBits = 2;

        private static H264BidirectionalModeDecision FindPrediction(ReadOnlySpan<byte> source, H264Picture past,
            H264Picture future, int x, int y, Span<byte> predictedPast, Span<byte> predictedFuture, Span<byte> predictedBoth,
            int motionBitWeight, H264Picture? target = null)
        {
            H264MotionSample anchor = future.MotionAt(H264ReferenceList.L0, x + 8, y + 8);
            (int pastX, int pastY, int futureX, int futureY) = ProjectMidpoint(anchor);
            Predict(past, x, y, pastX, pastY, predictedPast);
            Predict(future, x, y, futureX, futureY, predictedFuture);
            H264BiPredictionWeights.Average.Apply(predictedPast, predictedFuture, predictedBoth);
            int pastCost = H264SampleDifference.SumPackedMacroblock(source, predictedPast);
            int futureCost = H264SampleDifference.SumPackedMacroblock(source, predictedFuture);
            int directCost = H264SampleDifference.SumPackedMacroblock(source, predictedBoth);
            int minimumSingleListCost = motionBitWeight * (SingleListSyntaxBits + MinimumVectorBits);
            H264BidirectionalModeDecision direct = new((pastX, pastY), (futureX, futureY), null, default);
            if (directCost <= Math.Min(pastCost, futureCost) + minimumSingleListCost)
            {
                return direct;
            }

            ((int X, int Y) pastDifference, int pricedPast) = PriceSingleList(target, H264ReferenceList.L0, x, y,
                direct.Past, pastCost, directCost, motionBitWeight, minimumSingleListCost);
            ((int X, int Y) futureDifference, int pricedFuture) = PriceSingleList(target, H264ReferenceList.L1, x, y,
                direct.Future, futureCost, directCost, motionBitWeight, minimumSingleListCost);
            if (directCost <= Math.Min(pricedPast, pricedFuture))
            {
                return direct;
            }
            if (pricedPast <= pricedFuture)
            {
                return direct with { SingleList = H264ReferenceList.L0, Difference = pastDifference };
            }
            return direct with { SingleList = H264ReferenceList.L1, Difference = futureDifference };
        }

        private static ((int X, int Y) Difference, int Cost) PriceSingleList(H264Picture? target, H264ReferenceList list,
            int x, int y, (int X, int Y) vector, int distortion, int directCost, int motionBitWeight, int minimumCost)
        {
            int lowerBound = distortion + minimumCost;
            if (lowerBound >= directCost)
            {
                return (default, directCost);
            }
            if (target is null)
            {
                return (default, lowerBound);
            }

            (int px, int py) = H264MotionPrediction.Predict(target, list, x, y, 16, 16, 0, 0);
            (int dx, int dy) = (vector.X - px, vector.Y - py);
            int bits = SingleListSyntaxBits + H264MotionSearch.VectorBits(dx, dy);
            return ((dx, dy), distortion + motionBitWeight * bits);
        }
    }
}
