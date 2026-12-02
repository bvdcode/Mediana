// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264MotionSearch
    {
        private const int PredictorMinimumQuantizer = 18;
        private const int PredictorMaximumQuantizer = 35;

        private bool TryRetainPredictor(H264MotionReference cache, int range, int quantizer)
        {
            const int lumaSamples = 256;
            const int chromaSamples = H264SourceMacroblock.ByteCount - lumaSamples;
            int errorPerSample = (quantizer - 10) / 6;
            int lumaLimit = lumaSamples * errorPerSample;
            int chromaLimit = chromaSamples * errorPerSample;
            int limit = range * 4;
            int causalX = ClampCandidate(predicted.X, limit, cache.IntegerMotionSearch);
            int causalY = ClampCandidate(predicted.Y, limit, cache.IntegerMotionSearch);
            int preparedLuma = -1;

            if (initialLumaDifference <= 4 * lumaLimit)
            {
                preparedLuma = ComparePreparedPredictor(cache, causalX, causalY);
            }
            else
            {
                Evaluate(causalX, causalY);
            }
            if (TryKeepPredictor(lumaLimit, chromaLimit, preparedLuma))
            {
                return true;
            }

            H264MotionSample colocated = reference.MotionAt(H264ReferenceList.L0, position.X + 8, position.Y + 8);
            if (!colocated.Available || colocated.ReferenceIndex != 0)
            {
                return false;
            }
            int colocatedX = ClampCandidate(colocated.X, limit, cache.IntegerMotionSearch);
            int colocatedY = ClampCandidate(colocated.Y, limit, cache.IntegerMotionSearch);
            if ((colocatedX == causalX && colocatedY == causalY) || (colocatedX == motionX && colocatedY == motionY))
            {
                return false;
            }
            Evaluate(colocatedX, colocatedY);
            return motionX == colocatedX && motionY == colocatedY && TryKeepPredictor(lumaLimit, chromaLimit, -1);
        }

        private static int ClampCandidate(int motion, int limit, bool integerMotionSearch)
        {
            int bounded = Math.Clamp(motion, -limit, limit);
            return integerMotionSearch ? bounded / 4 * 4 : bounded;
        }

        private int ComparePreparedPredictor(H264MotionReference cache, int nextX, int nextY)
        {
            int bits = VectorBits(nextX - predicted.X, nextY - predicted.Y);
            int rate = bits * motionBitWeight;
            int limit = bestCost - rate;
            if (limit < 0 || (nextX == motionX && nextY == motionY))
            {
                return -1;
            }

            int x = position.X + (nextX >> 2);
            int y = position.Y + (nextY >> 2);
            Span<byte> luma = prediction[..256];
            int lumaDifference;
            if (((nextX | nextY) & 3) == 0)
            {
                ReadOnlySpan<byte> samples = IntegerLuma(cache, x, y);
                lumaDifference = H264SampleDifference.Sum16x16(source[..256], samples, cache.SampleStride, limit);
                if (lumaDifference > limit)
                {
                    return -1;
                }
                H264BlockRows.Copy(samples, cache.SampleStride, luma, 16, 16, 16);
            }
            else
            {
                H264LumaNeighborhood neighborhood = new(cache, x, y);
                neighborhood.Select(nextX & 3, nextY & 3).Write(luma);
                lumaDifference = H264SampleDifference.Sum16x16(source[..256], luma, 16, limit);
                if (lumaDifference > limit)
                {
                    return -1;
                }
            }

            WriteChromaPrediction(nextX, nextY);
            int difference = lumaDifference + H264SampleDifference.SumPackedChroma(source[256..], prediction[256..]);
            int cost = difference + rate;
            if (cost > bestCost || (cost == bestCost && bits >= bestVectorBits))
            {
                return -1;
            }

            bestCost = cost;
            bestVectorBits = bits;
            best = difference;
            motionX = nextX;
            motionY = nextY;
            return lumaDifference;
        }

        private bool TryKeepPredictor(int lumaLimit, int chromaLimit, int preparedLuma)
        {
            if (best > lumaLimit + chromaLimit)
            {
                return false;
            }
            if (best == 0)
            {
                source.CopyTo(prediction);
                return true;
            }
            if (preparedLuma < 0)
            {
                WritePrediction(copyIntegerSamples: true);
                preparedLuma = H264SampleDifference.Sum16x16(source[..256], prediction[..256], 16, lumaLimit);
            }
            return preparedLuma <= lumaLimit && best - preparedLuma <= chromaLimit && HasBalancedResidual(lumaLimit / 16);
        }

        private bool HasBalancedResidual(int limit)
        {
            int first = 0;
            int second = 0;
            int third = 0;
            int fourth = 0;
            // Stagger the sample phase between rows while checking bias across the entire block.
            for (int row = 0; row < 16; row++)
            {
                int start = row * 16 + (row & 3);
                first += source[start] - prediction[start];
                second += source[start + 4] - prediction[start + 4];
                third += source[start + 8] - prediction[start + 8];
                fourth += source[start + 12] - prediction[start + 12];
            }
            return Math.Abs(first) + Math.Abs(second) + Math.Abs(third) + Math.Abs(fourth) <= limit;
        }
    }
}
