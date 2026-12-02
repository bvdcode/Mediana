// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264MotionSearch
    {
        private bool Refine<TAnalysis>(int range, CancellationToken token, H264MotionReference? interpolation,
            H264IntegerMotionLimits? limits)
            where TAnalysis : struct, IH264MacroblockAnalysisStrategy
        {
            if (interpolation is { IntegerMotionSearch: true })
            {
                IncludeChroma();
                return true;
            }
            if (range == 0 || (best == 0 && motionX == predicted.X && motionY == predicted.Y))
            {
                IncludeChroma();
                return false;
            }
            int originX = motionX;
            int originY = motionY;
            bool quietInteger = false;
            if (interpolation is null)
            {
                RefineUncached<TAnalysis>(range, originX, originY, token);
            }
            else
            {
                quietInteger = !TAnalysis.Enabled && limits is H264IntegerMotionLimits threshold &&
                    TryKeepIntegerMotion(interpolation, threshold, token);
                if (!quietInteger)
                {
                    H264LumaNeighborhood neighborhood = new(interpolation,
                        position.X + (originX >> 2), position.Y + (originY >> 2));
                    RefineNeighborhood<TAnalysis>(neighborhood, range, originX, originY, token);
                }
            }
            IncludeChroma();
            int limit = range * 4;
            Evaluate(Math.Clamp(predicted.X, -limit, limit), Math.Clamp(predicted.Y, -limit, limit));
            return quietInteger;
        }

        private bool TryKeepIntegerMotion(H264MotionReference interpolation, H264IntegerMotionLimits limits, CancellationToken token)
        {
            int maximumDifference = limits.MaximumDifference;
            const int minimumIntegerGain = 32;
            if (best > maximumDifference ||
                (interpolation.RequireIntegerGain && ((motionX | motionY) == 0 ||
                initialLumaDifference - best < Math.Max(minimumIntegerGain, initialLumaDifference / 8))))
            {
                return false;
            }

            token.ThrowIfCancellationRequested();
            int x = position.X + (motionX >> 2);
            int y = position.Y + (motionY >> 2);
            if (!HasQuietLumaResidual(source, IntegerLuma(interpolation, x, y), interpolation.SampleStride, limits.MaximumVariance))
            {
                return false;
            }

            if (deferChroma)
            {
                int remaining = maximumDifference - best;
                int chroma = H264ChromaDifference.Sum8x8(reference, position.X, position.Y,
                    motionX, motionY, source[256..], remaining);
                if (chroma > remaining)
                {
                    return false;
                }

                best += chroma;
                bestCost = best + motionBitWeight * bestVectorBits;
                deferChroma = false;
            }
            return true;
        }

        private static ReadOnlySpan<byte> IntegerLuma(H264MotionReference interpolation, int x, int y)
        {
            int padding = interpolation.Range + 2;
            return interpolation.Samples[((y + padding) * interpolation.SampleStride + x + padding)..];
        }

        private static bool HasQuietLumaResidual(ReadOnlySpan<byte> source, ReadOnlySpan<byte> prediction, int stride, int maximumVariance)
        {
            const int samples = 16;
            const int maximumSum = samples;
            int maximumCenteredEnergy = samples * samples * maximumVariance;
            int maximumEnergy = (maximumCenteredEnergy + maximumSum * maximumSum) / samples;
            int sum = 0;
            int energy = 0;
            for (int row = 2; row < 16; row += 4)
            {
                int referenceRow = row * stride;
                int sourceRow = row * 16;
                for (int column = 2; column < 16; column += 4)
                {
                    int error = source[sourceRow + column] - prediction[referenceRow + column];
                    sum += error;
                    energy += error * error;
                }
                if (energy > maximumEnergy)
                {
                    return false;
                }
            }

            return Math.Abs(sum) <= maximumSum && samples * energy - sum * sum <= maximumCenteredEnergy;
        }
    }
}
