// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264DeblockingFilter
    {
        public static void Apply(Span<byte> pixels, int start, int stride, bool vertical, bool chroma,
            ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds) =>
            Apply(pixels, start, stride, vertical, chroma, chroma ? 2 : 4, strengths, thresholds);

        public static void Apply(Span<byte> pixels, int start, int stride, bool vertical, bool chroma,
            int segmentLength, ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds)
        {
            if (!chroma && segmentLength == 8 && Avx2.IsSupported && strengths.Length >= 4)
            {
                Span<byte> first = stackalloc byte[4];
                first[0] = strengths[0];
                first[1] = strengths[0];
                first[2] = strengths[1];
                first[3] = strengths[1];
                Span<byte> second = stackalloc byte[4];
                second[0] = strengths[2];
                second[1] = strengths[2];
                second[2] = strengths[3];
                second[3] = strengths[3];
                if (vertical)
                {
                    H264DeblockingVector.TryApplyVerticalLuma16(pixels, start, stride, first, thresholds);
                    H264DeblockingVector.TryApplyVerticalLuma16(pixels, start + 16 * stride, stride, second, thresholds);
                }
                else
                {
                    H264DeblockingVector.TryApplyHorizontalLuma16(pixels, start, stride, first, thresholds);
                    H264DeblockingVector.TryApplyHorizontalLuma16(pixels, start + 16, stride, second, thresholds);
                }
                return;
            }
            if (!vertical && !chroma && segmentLength == 4 && H264DeblockingVector.TryApplyHorizontalLuma16(
                pixels, start, stride, strengths, thresholds))
            {
                return;
            }
            if (vertical && !chroma && segmentLength == 4 && H264DeblockingVector.TryApplyVerticalLuma16(
                pixels, start, stride, strengths, thresholds))
            {
                return;
            }
            if (segmentLength >= 2 && Sse2.IsSupported)
            {
                int size = 4 * segmentLength;
                for (int offset = 0; offset < size; offset += 8)
                {
                    ExpandStrengths(strengths, segmentLength, offset, thresholds,
                        out Vector128<short> boundary, out Vector128<short> clipping);
                    int position = start + offset * (vertical ? stride : 1);
                    H264DeblockingSamples samples = H264DeblockingVector.Read(pixels, position, stride, vertical);
                    if (H264DeblockingVector.Filter(ref samples, boundary, clipping, thresholds, chroma))
                    {
                        H264DeblockingVector.Write(pixels, position, stride, vertical, samples);
                    }
                }
                return;
            }
            ApplyScalar<byte>(pixels, start, stride, vertical, chroma, segmentLength, strengths, thresholds, byte.MaxValue);
        }

        public static void Apply(Span<ushort> pixels, int start, int stride, bool vertical, bool chroma,
            int segmentLength, ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds, int maximum)
        {
            // The largest sum is 8 * maximum + 4, which fits signed lanes through 12-bit precision.
            if (segmentLength < 2 || maximum > 4095 || !Vector128.IsHardwareAccelerated || (vertical && !Sse2.IsSupported))
            {
                ApplyScalar(pixels, start, stride, vertical, chroma, segmentLength, strengths, thresholds, maximum);
                return;
            }
            Span<short> surface = MemoryMarshal.Cast<ushort, short>(pixels);
            // Specialize the whole edge loop. Chroma uses four taps and updates only P0 and Q0.
            if (chroma)
            {
                ApplyWide(surface, start, stride, vertical, true, segmentLength, strengths, thresholds, maximum);
            }
            else
            {
                ApplyWide(surface, start, stride, vertical, false, segmentLength, strengths, thresholds, maximum);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyWide(Span<short> surface, int start, int stride, bool vertical, bool chroma,
            int segmentLength, ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds, int maximum)
        {
            int size = 4 * segmentLength;
            for (int offset = 0; offset < size; offset += 8)
            {
                ExpandStrengths(strengths, segmentLength, offset, thresholds,
                    out Vector128<short> boundary, out Vector128<short> clipping);
                int position = start + offset * (vertical ? stride : 1);
                H264DeblockingSamples samples = vertical
                    ? H264DeblockingVector.ReadVertical(surface, position, stride)
                    : H264DeblockingVector.ReadHorizontal(surface, position, stride, chroma);
                if (H264DeblockingVector.Filter(ref samples, boundary, clipping, thresholds, chroma))
                {
                    if (vertical)
                    {
                        H264DeblockingVector.WriteVertical(surface, position, stride, samples, maximum);
                    }
                    else
                    {
                        H264DeblockingVector.WriteHorizontal(surface, position, stride, samples, maximum, chroma);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ExpandStrengths(ReadOnlySpan<byte> strengths, int segmentLength, int offset,
            in H264DeblockingThresholds thresholds, out Vector128<short> boundary, out Vector128<short> clipping)
        {
            if (Ssse3.IsSupported)
            {
                Vector128<byte> groups = Vector128.CreateScalar(MemoryMarshal.Read<uint>(strengths)).AsByte();
                Vector128<byte> pairs = Sse2.UnpackLow(groups, groups);
                if (segmentLength == 4)
                {
                    pairs = Sse2.UnpackLow(pairs, pairs);
                    if (offset != 0)
                    {
                        pairs = Sse2.ShiftRightLogical128BitLane(pairs, 8);
                    }
                }
                boundary = Vector128.WidenLower(pairs).AsInt16();
                // Select both bytes of a signed clipping value for each lane.
                Vector128<short> table = Vector128.Create((short)0, (short)thresholds.First,
                    (short)thresholds.Second, (short)thresholds.Third, 0, 0, 0, 0);
                Vector128<byte> indices = Sse2.UnpackLow(pairs, pairs);
                indices = indices + indices + Vector128.Create((ushort)0x0100).AsByte();
                clipping = Ssse3.Shuffle(table.AsByte(), indices).AsInt16();
                return;
            }
            ExpandScalar(strengths, segmentLength, offset, thresholds, out boundary, out clipping);
        }

        private static void ExpandScalar(ReadOnlySpan<byte> strengths, int segmentLength, int offset,
            in H264DeblockingThresholds thresholds, out Vector128<short> boundary, out Vector128<short> clipping)
        {
            int segment = offset / segmentLength;
            short first = strengths[segment];
            short second = strengths[segment + 1];
            short firstClip = thresholds.Clipping(first);
            short secondClip = thresholds.Clipping(second);
            if (segmentLength == 2)
            {
                short third = strengths[2];
                short fourth = strengths[3];
                short thirdClip = thresholds.Clipping(third);
                short fourthClip = thresholds.Clipping(fourth);
                boundary = Vector128.Create(first, first, second, second, third, third, fourth, fourth);
                clipping = Vector128.Create(firstClip, firstClip, secondClip, secondClip, thirdClip, thirdClip, fourthClip, fourthClip);
            }
            else
            {
                boundary = Vector128.Create(first, first, first, first, second, second, second, second);
                clipping = Vector128.Create(firstClip, firstClip, firstClip, firstClip, secondClip, secondClip, secondClip, secondClip);
            }
        }

        public static void ApplyScalar<TSample>(Span<TSample> pixels, int start, int stride, bool vertical, bool chroma,
            int segmentLength, ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds, int maximum)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int step = vertical ? 1 : stride;
            int along = vertical ? stride : 1;
            for (int segment = 0; segment < 4; segment++)
            {
                int strength = strengths[segment];
                int tc = thresholds.Clipping(strength);
                if (strength == 0)
                {
                    continue;
                }
                for (int offset = 0; offset < segmentLength; offset++)
                {
                    Filter(pixels, start + (segment * segmentLength + offset) * along, step,
                        thresholds.Alpha, thresholds.Beta, tc, strength == 4, chroma, maximum);
                }
            }
        }

        private static void Filter<TSample>(Span<TSample> pixels, int position, int step, int alpha, int beta,
            int tc0, bool strong, bool chroma, int maximum)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int p0 = int.CreateTruncating(pixels[position - step]);
            int p1 = int.CreateTruncating(pixels[position - 2 * step]);
            int p2 = int.CreateTruncating(pixels[position - 3 * step]);
            int q0 = int.CreateTruncating(pixels[position]);
            int q1 = int.CreateTruncating(pixels[position + step]);
            int q2 = int.CreateTruncating(pixels[position + 2 * step]);
            int difference = Math.Abs(p0 - q0);
            if (difference >= alpha || Math.Abs(p1 - p0) >= beta || Math.Abs(q1 - q0) >= beta)
            {
                return;
            }
            bool ap = Math.Abs(p2 - p0) < beta;
            bool aq = Math.Abs(q2 - q0) < beta;
            if (strong)
            {
                bool wide = !chroma && difference < ((alpha >> 2) + 2);
                if (wide && ap)
                {
                    int p3 = int.CreateTruncating(pixels[position - 4 * step]);
                    pixels[position - step] = TSample.CreateTruncating((p2 + 2 * p1 + 2 * p0 + 2 * q0 + q1 + 4) >> 3);
                    pixels[position - 2 * step] = TSample.CreateTruncating((p2 + p1 + p0 + q0 + 2) >> 2);
                    pixels[position - 3 * step] = TSample.CreateTruncating((2 * p3 + 3 * p2 + p1 + p0 + q0 + 4) >> 3);
                }
                else
                {
                    pixels[position - step] = TSample.CreateTruncating((2 * p1 + p0 + q1 + 2) >> 2);
                }
                if (wide && aq)
                {
                    int q3 = int.CreateTruncating(pixels[position + 3 * step]);
                    pixels[position] = TSample.CreateTruncating((p1 + 2 * p0 + 2 * q0 + 2 * q1 + q2 + 4) >> 3);
                    pixels[position + step] = TSample.CreateTruncating((p0 + q0 + q1 + q2 + 2) >> 2);
                    pixels[position + 2 * step] = TSample.CreateTruncating((2 * q3 + 3 * q2 + q1 + q0 + p0 + 4) >> 3);
                }
                else
                {
                    pixels[position] = TSample.CreateTruncating((2 * q1 + q0 + p1 + 2) >> 2);
                }
                return;
            }
            int tc = chroma ? tc0 + 1 : tc0 + (ap ? 1 : 0) + (aq ? 1 : 0);
            int delta = Math.Clamp((((q0 - p0) << 2) + p1 - q1 + 4) >> 3, -tc, tc);
            pixels[position - step] = TSample.CreateTruncating(Math.Clamp(p0 + delta, 0, maximum));
            pixels[position] = TSample.CreateTruncating(Math.Clamp(q0 - delta, 0, maximum));
            if (!chroma && ap)
            {
                pixels[position - 2 * step] = TSample.CreateTruncating((p1 + Math.Clamp((p2 + ((p0 + q0 + 1) >> 1) - 2 * p1) >> 1, -tc0, tc0)));
            }
            if (!chroma && aq)
            {
                pixels[position + step] = TSample.CreateTruncating((q1 + Math.Clamp((q2 + ((p0 + q0 + 1) >> 1) - 2 * q1) >> 1, -tc0, tc0)));
            }
        }
    }
}
