// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Av1
{
    internal static class Av1LoopFilterKernel
    {
        internal static int CoefficientShift<T>(int bitDepth) where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(byte))
            {
                ArgumentOutOfRangeException.ThrowIfNotEqual(bitDepth, 8);
                return 0;
            }
            return bitDepth switch
            {
                8 => 0,
                10 => 2,
                12 => 4,
                _ => throw new ArgumentOutOfRangeException(nameof(bitDepth))
            };
        }

        internal static void ApplyEdge<T>(Span<T> pixels, int origin, int across, int along, int size, bool chroma,
            int limit, int boundaryLimit, int threshold, int coefficientShift) where T : unmanaged, IBinaryInteger<T>
        {
            int flatThreshold = 1 << coefficientShift;
            int center = 128 << coefficientShift;
            limit <<= coefficientShift;
            boundaryLimit <<= coefficientShift;
            threshold <<= coefficientShift;
            for (int lane = 0; lane < 4; lane++)
            {
                ApplyLine(pixels, origin + lane * along, across, size, chroma, limit, boundaryLimit, threshold, flatThreshold, center);
            }
        }

        private static void ApplyLine<T>(Span<T> pixels, int origin, int step, int size, bool chroma,
            int limit, int boundaryLimit, int threshold, int flatThreshold, int center) where T : unmanaged, IBinaryInteger<T>
        {
            int p0 = int.CreateTruncating(pixels[origin - step]);
            int q0 = int.CreateTruncating(pixels[origin]);
            int p1 = int.CreateTruncating(pixels[origin - 2 * step]);
            int q1 = int.CreateTruncating(pixels[origin + step]);
            if (Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > boundaryLimit) { return; }
            int difference = Math.Max(Math.Abs(p1 - p0), Math.Abs(q1 - q0));
            if (difference > limit) { return; }

            if (size > 4)
            {
                int p2 = int.CreateTruncating(pixels[origin - 3 * step]);
                int q2 = int.CreateTruncating(pixels[origin + 2 * step]);
                if (Math.Max(Math.Abs(p2 - p1), Math.Abs(q2 - q1)) > limit) { return; }
                int flatness = Math.Max(difference, Math.Max(Math.Abs(p2 - p0), Math.Abs(q2 - q0)));
                if (!chroma)
                {
                    int p3 = int.CreateTruncating(pixels[origin - 4 * step]);
                    int q3 = int.CreateTruncating(pixels[origin + 3 * step]);
                    if (Math.Max(Math.Abs(p3 - p2), Math.Abs(q3 - q2)) > limit) { return; }
                    flatness = Math.Max(flatness, Math.Max(Math.Abs(p3 - p0), Math.Abs(q3 - q0)));
                }
                if (flatness <= flatThreshold)
                {
                    bool wide = size == 16 && IsOuterFlat(pixels, origin, step, p0, q0, flatThreshold);
                    int taps = wide ? 6 : chroma ? 2 : 3;
                    FilterFlat(pixels, origin, step, taps, wide || chroma, wide ? 4 : 3);
                    return;
                }
            }
            Narrow(pixels, origin, step, difference > threshold, p1, p0, q0, q1, center);
        }

        private static bool IsOuterFlat<T>(ReadOnlySpan<T> pixels, int origin, int step, int p0, int q0, int threshold)
            where T : unmanaged, IBinaryInteger<T>
        {
            for (int index = 4; index < 7; index++)
            {
                int p = int.CreateTruncating(pixels[origin - (index + 1) * step]);
                int q = int.CreateTruncating(pixels[origin + index * step]);
                if (Math.Abs(p - p0) > threshold || Math.Abs(q - q0) > threshold) { return false; }
            }
            return true;
        }

        private static void FilterFlat<T>(Span<T> pixels, int origin, int step, int taps, bool doubleNeighbors, int shift)
            where T : unmanaged, IBinaryInteger<T>
        {
            Span<int> samples = stackalloc int[2 * taps + 2];
            int destination = origin - taps * step;
            int source = destination - step;
            for (int index = 0; index < samples.Length; index++, source += step)
            {
                samples[index] = int.CreateTruncating(pixels[source]);
            }
            int sum = samples[0] * taps + (1 << (shift - 1));
            for (int index = 1; index <= taps + 1; index++)
            {
                sum += samples[index];
            }
            int last = samples.Length - 1;
            for (int center = 1; center < last; center++)
            {
                int weighted = sum + samples[center];
                if (doubleNeighbors)
                {
                    weighted += samples[center - 1] + samples[center + 1];
                }
                pixels[destination] = T.CreateTruncating(weighted >> shift);
                destination += step;
                sum += samples[Math.Min(center + taps + 1, last)] - samples[Math.Max(center - taps, 0)];
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Narrow<T>(Span<T> pixels, int origin, int step, bool highVariance, int p1, int p0, int q0, int q1, int center) where T : unmanaged, IBinaryInteger<T>
        {
            int filter = highVariance ? Clamp(p1 - q1, center) : 0;
            filter = Clamp(filter + 3 * (q0 - p0), center);
            int right = Clamp(filter + 4, center) >> 3;
            int left = Clamp(filter + 3, center) >> 3;
            pixels[origin] = T.CreateTruncating(Clamp(q0 - center - right, center) + center);
            pixels[origin - step] = T.CreateTruncating(Clamp(p0 - center + left, center) + center);
            if (!highVariance)
            {
                int outside = (right + 1) >> 1;
                pixels[origin + step] = T.CreateTruncating(Clamp(q1 - center - outside, center) + center);
                pixels[origin - step * 2] = T.CreateTruncating(Clamp(p1 - center + outside, center) + center);
            }
        }

        private static int Clamp(int value, int center) => Math.Clamp(value, -center, center - 1);
    }
}
