// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Vp9
{
    internal static class Vp9LoopFilter
    {
        internal static void ApplyLines<T>(Span<T> samples, int offset, int step, int lineStep, int lineCount,
            int size, Vp9LoopFilterThresholds thresholds)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(byte))
            {
                ApplyByteLines(MemoryMarshal.Cast<T, byte>(samples), offset, step, lineStep, lineCount, size, thresholds);
                return;
            }
            for (int line = 0; line < lineCount; line++, offset += lineStep)
            {
                Apply(samples, offset, step, size, thresholds);
            }
        }

        private static void ApplyByteLines(Span<byte> samples, int offset, int step, int lineStep, int lineCount,
            int size, Vp9LoopFilterThresholds thresholds)
        {
            for (int line = 0; line < lineCount; line++, offset += lineStep)
            {
                ApplyByte(samples, offset, step, size, thresholds);
            }
        }

        private static void ApplyByte(Span<byte> samples, int offset, int step, int size,
            Vp9LoopFilterThresholds thresholds)
        {
            int p0 = samples[offset - step], p1 = samples[offset - 2 * step];
            int p2 = samples[offset - 3 * step], p3 = samples[offset - 4 * step];
            int q0 = samples[offset], q1 = samples[offset + step];
            int q2 = samples[offset + 2 * step], q3 = samples[offset + 3 * step];
            int limit = thresholds.Interior;
            int pVariation = Math.Abs(p1 - p0), qVariation = Math.Abs(q1 - q0);
            if (Math.Abs(p3 - p2) > limit || Math.Abs(p2 - p1) > limit || pVariation > limit ||
                qVariation > limit || Math.Abs(q2 - q1) > limit || Math.Abs(q3 - q2) > limit ||
                Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > thresholds.Boundary)
            {
                return;
            }
            int scale = thresholds.Flatness;
            bool flat = size > 0 && pVariation <= scale && Math.Abs(p2 - p0) <= scale && Math.Abs(p3 - p0) <= scale &&
                qVariation <= scale && Math.Abs(q2 - q0) <= scale && Math.Abs(q3 - q0) <= scale;
            if (flat)
            {
                if (size != 2 || !TryApplyWideByte(samples, offset, step, p0, q0, scale))
                {
                    ApplyFlatByte(samples, offset, step, p3, p2, p1, p0, q0, q1, q2, q3);
                }
                return;
            }
            int middle = thresholds.Midpoint;
            bool hev = pVariation > thresholds.HighVariance || qVariation > thresholds.HighVariance;
            int filter = hev ? Math.Clamp(p1 - q1, -middle, middle - 1) : 0;
            filter = Math.Clamp(filter + 3 * (q0 - p0), -middle, middle - 1);
            int first = Math.Clamp(filter + 4, -middle, middle - 1) >> 3;
            int second = Math.Clamp(filter + 3, -middle, middle - 1) >> 3;
            samples[offset] = (byte)Math.Clamp(q0 - first, 0, 2 * middle - 1);
            samples[offset - step] = (byte)Math.Clamp(p0 + second, 0, 2 * middle - 1);
            if (!hev)
            {
                int outer = (first + 1) >> 1;
                samples[offset + step] = (byte)Math.Clamp(q1 - outer, 0, 2 * middle - 1);
                samples[offset - 2 * step] = (byte)Math.Clamp(p1 + outer, 0, 2 * middle - 1);
            }
        }

        private static void ApplyFlatByte(Span<byte> samples, int offset, int step, int p3, int p2, int p1, int p0,
            int q0, int q1, int q2, int q3)
        {
            int sum = 3 * p3 + p2 + p1 + p0 + q0 + 4;
            samples[offset - 3 * step] = (byte)((sum + p2) >> 3);
            sum += q1 - p3;
            samples[offset - 2 * step] = (byte)((sum + p1) >> 3);
            sum += q2 - p3;
            samples[offset - step] = (byte)((sum + p0) >> 3);
            sum += q3 - p3;
            samples[offset] = (byte)((sum + q0) >> 3);
            sum += q3 - p2;
            samples[offset + step] = (byte)((sum + q1) >> 3);
            sum += q3 - p1;
            samples[offset + 2 * step] = (byte)((sum + q2) >> 3);
        }

        private static bool TryApplyWideByte(Span<byte> samples, int offset, int step, int p0, int q0, int scale)
        {
            const int Half = 8;
            const int Count = 2 * Half;
            Span<int> input = stackalloc int[Count];
            for (int distance = 4; distance < Half; distance++)
            {
                int before = samples[offset - (distance + 1) * step];
                int after = samples[offset + distance * step];
                if (Math.Abs(before - p0) > scale || Math.Abs(after - q0) > scale)
                {
                    return false;
                }
                input[Half - 1 - distance] = before;
                input[Half + distance] = after;
            }
            input[Half - 1] = p0;
            input[Half] = q0;
            for (int distance = 1; distance < 4; distance++)
            {
                input[Half - 1 - distance] = samples[offset - (distance + 1) * step];
                input[Half + distance] = samples[offset + distance * step];
            }

            int left = input[0], right = input[Count - 1];
            int sum = (Half - 1) * left + Half;
            for (int i = 1; i <= Half; i++)
            {
                sum += input[i];
            }
            offset -= (Half - 1) * step;
            for (int i = 1; i < Half; i++, offset += step)
            {
                samples[offset] = (byte)((sum + input[i]) >> 4);
                sum += input[i + Half] - left;
            }
            for (int i = Half; i < Count - 1; i++, offset += step)
            {
                samples[offset] = (byte)((sum + input[i]) >> 4);
                sum += right - input[i - Half + 1];
            }
            return true;
        }

        private static void Apply<T>(Span<T> samples, int offset, int step, int size, Vp9LoopFilterThresholds thresholds)
            where T : unmanaged, IBinaryInteger<T>
        {
            int p0 = int.CreateTruncating(samples[offset - step]), p1 = int.CreateTruncating(samples[offset - 2 * step]);
            int p2 = int.CreateTruncating(samples[offset - 3 * step]), p3 = int.CreateTruncating(samples[offset - 4 * step]);
            int q0 = int.CreateTruncating(samples[offset]), q1 = int.CreateTruncating(samples[offset + step]);
            int q2 = int.CreateTruncating(samples[offset + 2 * step]), q3 = int.CreateTruncating(samples[offset + 3 * step]);
            int limit = thresholds.Interior;
            int pVariation = Math.Abs(p1 - p0), qVariation = Math.Abs(q1 - q0);
            if (Math.Abs(p3 - p2) > limit || Math.Abs(p2 - p1) > limit || pVariation > limit ||
                qVariation > limit || Math.Abs(q2 - q1) > limit || Math.Abs(q3 - q2) > limit ||
                Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 > thresholds.Boundary)
            {
                return;
            }
            int scale = thresholds.Flatness;
            bool flat = size > 0 && pVariation <= scale && Math.Abs(p2 - p0) <= scale && Math.Abs(p3 - p0) <= scale &&
                qVariation <= scale && Math.Abs(q2 - q0) <= scale && Math.Abs(q3 - q0) <= scale;
            if (flat)
            {
                if (size != 2 || !TryApplyWide(samples, offset, step, p0, q0, scale))
                {
                    ApplyFlat(samples, offset, step, p3, p2, p1, p0, q0, q1, q2, q3);
                }
                return;
            }
            int middle = thresholds.Midpoint;
            bool hev = pVariation > thresholds.HighVariance || qVariation > thresholds.HighVariance;
            int filter = hev ? Math.Clamp(p1 - q1, -middle, middle - 1) : 0;
            filter = Math.Clamp(filter + 3 * (q0 - p0), -middle, middle - 1);
            int first = Math.Clamp(filter + 4, -middle, middle - 1) >> 3, second = Math.Clamp(filter + 3, -middle, middle - 1) >> 3;
            samples[offset] = T.CreateTruncating(Math.Clamp(q0 - first, 0, 2 * middle - 1));
            samples[offset - step] = T.CreateTruncating(Math.Clamp(p0 + second, 0, 2 * middle - 1));
            if (!hev)
            {
                int outer = (first + 1) >> 1;
                samples[offset + step] = T.CreateTruncating(Math.Clamp(q1 - outer, 0, 2 * middle - 1));
                samples[offset - 2 * step] = T.CreateTruncating(Math.Clamp(p1 + outer, 0, 2 * middle - 1));
            }
        }

        private static void ApplyFlat<T>(Span<T> samples, int offset, int step, int p3, int p2, int p1, int p0,
            int q0, int q1, int q2, int q3) where T : unmanaged, IBinaryInteger<T>
        {
            int sum = 3 * p3 + p2 + p1 + p0 + q0 + 4;
            samples[offset - 3 * step] = T.CreateTruncating((sum + p2) >> 3);
            sum += q1 - p3;
            samples[offset - 2 * step] = T.CreateTruncating((sum + p1) >> 3);
            sum += q2 - p3;
            samples[offset - step] = T.CreateTruncating((sum + p0) >> 3);
            sum += q3 - p3;
            samples[offset] = T.CreateTruncating((sum + q0) >> 3);
            sum += q3 - p2;
            samples[offset + step] = T.CreateTruncating((sum + q1) >> 3);
            sum += q3 - p1;
            samples[offset + 2 * step] = T.CreateTruncating((sum + q2) >> 3);
        }

        private static bool TryApplyWide<T>(Span<T> samples, int offset, int step, int p0, int q0, int scale)
            where T : unmanaged, IBinaryInteger<T>
        {
            const int Half = 8;
            const int Count = 2 * Half;
            Span<int> input = stackalloc int[Count];
            for (int distance = 4; distance < Half; distance++)
            {
                int before = int.CreateTruncating(samples[offset - (distance + 1) * step]);
                int after = int.CreateTruncating(samples[offset + distance * step]);
                if (Math.Abs(before - p0) > scale || Math.Abs(after - q0) > scale)
                {
                    return false;
                }
                input[Half - 1 - distance] = before;
                input[Half + distance] = after;
            }
            input[Half - 1] = p0;
            input[Half] = q0;
            for (int distance = 1; distance < 4; distance++)
            {
                input[Half - 1 - distance] = int.CreateTruncating(samples[offset - (distance + 1) * step]);
                input[Half + distance] = int.CreateTruncating(samples[offset + distance * step]);
            }

            int left = input[0], right = input[Count - 1];
            int sum = (Half - 1) * left + Half;
            for (int i = 1; i <= Half; i++)
            {
                sum += input[i];
            }
            offset -= (Half - 1) * step;
            for (int i = 1; i < Half; i++, offset += step)
            {
                samples[offset] = T.CreateTruncating((sum + input[i]) >> 4);
                sum += input[i + Half] - left;
            }
            for (int i = Half; i < Count - 1; i++, offset += step)
            {
                samples[offset] = T.CreateTruncating((sum + input[i]) >> 4);
                sum += right - input[i - Half + 1];
            }
            return true;
        }
    }
}
