// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.H264
{
    internal static partial class H264DeblockingVector
    {
        internal static bool TryApplyHorizontalLuma16(Span<byte> pixels, int position, int stride,
            ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds)
        {
            if (!Avx2.IsSupported || strengths.Length < 4)
            {
                return false;
            }

            Samples samples = ReadHorizontal16(pixels, position, stride);
            ExpandStrengths16(strengths, thresholds, out Vector256<short> expanded, out Vector256<short> clipping);
            Vector256<short> beta = Vector256.Create((short)thresholds.Beta);
            Vector256<short> difference = Vector256.Abs(samples.P0 - samples.Q0);
            Vector256<short> enabled = Enabled(samples, expanded, beta, difference, thresholds.Alpha);
            if (enabled == Vector256<short>.Zero)
            {
                return true;
            }

            Vector256<short> strong = Vector256.Equals(expanded, Vector256.Create((short)4)) & enabled;
            Vector256<short> normal = Vector256.LessThan(expanded, Vector256.Create((short)4)) & enabled;
            if (normal != Vector256<short>.Zero)
            {
                Normal(ref samples, normal, clipping, beta);
            }
            if (strong != Vector256<short>.Zero)
            {
                Strong(ref samples, strong, difference, thresholds);
            }
            WriteHorizontal16(pixels, position, stride, samples);
            return true;
        }

        internal static bool TryApplyVerticalLuma16(Span<byte> pixels, int position, int stride,
            ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds)
        {
            if (!Avx2.IsSupported || strengths.Length < 4)
            {
                return false;
            }

            Samples samples = ReadVertical16(pixels, position, stride);
            ExpandStrengths16(strengths, thresholds, out Vector256<short> expanded, out Vector256<short> clipping);
            Vector256<short> beta = Vector256.Create((short)thresholds.Beta);
            Vector256<short> difference = Vector256.Abs(samples.P0 - samples.Q0);
            Vector256<short> enabled = Enabled(samples, expanded, beta, difference, thresholds.Alpha);
            if (enabled == Vector256<short>.Zero)
            {
                return true;
            }

            Vector256<short> strong = Vector256.Equals(expanded, Vector256.Create((short)4)) & enabled;
            Vector256<short> normal = Vector256.LessThan(expanded, Vector256.Create((short)4)) & enabled;
            if (normal != Vector256<short>.Zero)
            {
                Normal(ref samples, normal, clipping, beta);
            }
            if (strong != Vector256<short>.Zero)
            {
                Strong(ref samples, strong, difference, thresholds);
            }
            WriteVertical16(pixels, position, stride, samples);
            return true;
        }

        internal static bool TryApplyVerticalChroma16(Span<byte> pixels, int position, int stride, uint groups,
            in H264DeblockingThresholds thresholds)
        {
            if (!Avx2.IsSupported)
            {
                return false;
            }

            Samples samples = ReadVertical16(pixels, position, stride);
            ExpandStrengths16(groups, thresholds, out Vector256<short> expanded, out Vector256<short> clipping);
            Vector256<short> beta = Vector256.Create((short)thresholds.Beta);
            Vector256<short> difference = Vector256.Abs(samples.P0 - samples.Q0);
            Vector256<short> enabled = Enabled(samples, expanded, beta, difference, thresholds.Alpha);
            if (enabled == Vector256<short>.Zero)
            {
                return true;
            }

            Vector256<short> strong = Vector256.Equals(expanded, Vector256.Create((short)4)) & enabled;
            Vector256<short> normal = Vector256.LessThan(expanded, Vector256.Create((short)4)) & enabled;
            if (normal != Vector256<short>.Zero)
            {
                NormalChroma(ref samples, normal, clipping);
            }
            if (strong != Vector256<short>.Zero)
            {
                StrongChroma(ref samples, strong);
            }
            WriteVertical16(pixels, position, stride, samples);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<short> Enabled(in Samples samples, Vector256<short> strengths,
            Vector256<short> beta, Vector256<short> difference, int alpha) =>
            Vector256.GreaterThan(strengths, Vector256<short>.Zero)
                & Vector256.LessThan(difference, Vector256.Create((short)alpha))
                & Vector256.LessThan(Vector256.Abs(samples.P1 - samples.P0), beta)
                & Vector256.LessThan(Vector256.Abs(samples.Q1 - samples.Q0), beta);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Normal(ref Samples samples, Vector256<short> mask, Vector256<short> clipping,
            Vector256<short> beta)
        {
            Vector256<short> p0 = samples.P0;
            Vector256<short> q0 = samples.Q0;
            Vector256<short> ap = Vector256.LessThan(Vector256.Abs(samples.P2 - p0), beta);
            Vector256<short> aq = Vector256.LessThan(Vector256.Abs(samples.Q2 - q0), beta);
            Vector256<short> tc = clipping - ap - aq;
            Vector256<short> delta = Vector256.ShiftRightArithmetic(
                Vector256.ShiftLeft(q0 - p0, 2) + samples.P1 - samples.Q1 + Vector256.Create((short)4), 3);
            delta = Clip(delta, tc);
            samples.P0 = Vector256.ConditionalSelect(mask, p0 + delta, p0);
            samples.Q0 = Vector256.ConditionalSelect(mask, q0 - delta, q0);

            Vector256<short> average = Vector256.ShiftRightArithmetic(p0 + q0 + Vector256.Create((short)1), 1);
            Vector256<short> dp = Vector256.ShiftRightArithmetic(samples.P2 + average - Vector256.ShiftLeft(samples.P1, 1), 1);
            Vector256<short> dq = Vector256.ShiftRightArithmetic(samples.Q2 + average - Vector256.ShiftLeft(samples.Q1, 1), 1);
            samples.P1 = Vector256.ConditionalSelect(mask & ap, samples.P1 + Clip(dp, clipping), samples.P1);
            samples.Q1 = Vector256.ConditionalSelect(mask & aq, samples.Q1 + Clip(dq, clipping), samples.Q1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void NormalChroma(ref Samples samples, Vector256<short> mask, Vector256<short> clipping)
        {
            Vector256<short> delta = Vector256.ShiftRightArithmetic(
                Vector256.ShiftLeft(samples.Q0 - samples.P0, 2) + samples.P1 - samples.Q1 + Vector256.Create((short)4), 3);
            delta = Clip(delta, clipping + Vector256.Create((short)1));
            samples.P0 = Vector256.ConditionalSelect(mask, samples.P0 + delta, samples.P0);
            samples.Q0 = Vector256.ConditionalSelect(mask, samples.Q0 - delta, samples.Q0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Strong(ref Samples samples, Vector256<short> mask, Vector256<short> difference,
            in H264DeblockingThresholds thresholds)
        {
            Vector256<short> p2 = samples.P2;
            Vector256<short> p1 = samples.P1;
            Vector256<short> p0 = samples.P0;
            Vector256<short> q0 = samples.Q0;
            Vector256<short> q1 = samples.Q1;
            Vector256<short> q2 = samples.Q2;
            Vector256<short> two = Vector256.Create((short)2);
            Vector256<short> four = Vector256.Create((short)4);
            Vector256<short> beta = Vector256.Create((short)thresholds.Beta);
            Vector256<short> wide = Vector256.LessThan(difference,
                Vector256.Create((short)((thresholds.Alpha >> 2) + 2))) & mask;
            Vector256<short> ap = Vector256.LessThan(Vector256.Abs(p2 - p0), beta) & wide;
            Vector256<short> aq = Vector256.LessThan(Vector256.Abs(q2 - q0), beta) & wide;
            Vector256<short> filteredP0 = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(p1, 1) + p0 + q1 + two, 2);
            Vector256<short> filteredQ0 = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(q1, 1) + q0 + p1 + two, 2);
            filteredP0 = Vector256.ConditionalSelect(ap,
                Vector256.ShiftRightArithmetic(p2 + Vector256.ShiftLeft(p1 + p0 + q0, 1) + q1 + four, 3), filteredP0);
            filteredQ0 = Vector256.ConditionalSelect(aq,
                Vector256.ShiftRightArithmetic(p1 + Vector256.ShiftLeft(p0 + q0 + q1, 1) + q2 + four, 3), filteredQ0);
            samples.P1 = Vector256.ConditionalSelect(ap, Vector256.ShiftRightArithmetic(p2 + p1 + p0 + q0 + two, 2), p1);
            samples.Q1 = Vector256.ConditionalSelect(aq, Vector256.ShiftRightArithmetic(p0 + q0 + q1 + q2 + two, 2), q1);
            samples.P2 = Vector256.ConditionalSelect(ap,
                Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(samples.P3 + p2, 1) + p2 + p1 + p0 + q0 + four, 3), p2);
            samples.Q2 = Vector256.ConditionalSelect(aq,
                Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(samples.Q3 + q2, 1) + q2 + q1 + q0 + p0 + four, 3), q2);
            samples.P0 = Vector256.ConditionalSelect(mask, filteredP0, p0);
            samples.Q0 = Vector256.ConditionalSelect(mask, filteredQ0, q0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StrongChroma(ref Samples samples, Vector256<short> mask)
        {
            Vector256<short> two = Vector256.Create((short)2);
            Vector256<short> filteredP0 = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(samples.P1, 1)
                + samples.P0 + samples.Q1 + two, 2);
            Vector256<short> filteredQ0 = Vector256.ShiftRightArithmetic(Vector256.ShiftLeft(samples.Q1, 1)
                + samples.Q0 + samples.P1 + two, 2);
            samples.P0 = Vector256.ConditionalSelect(mask, filteredP0, samples.P0);
            samples.Q0 = Vector256.ConditionalSelect(mask, filteredQ0, samples.Q0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<short> Clip(Vector256<short> value, Vector256<short> limit) =>
            Vector256.Min(Vector256.Max(value, -limit), limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ExpandStrengths16(ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds,
            out Vector256<short> expanded, out Vector256<short> clipping)
        {
            short first = strengths[0];
            short second = strengths[1];
            short third = strengths[2];
            short fourth = strengths[3];
            expanded = Vector256.Create(first, first, first, first, second, second, second, second,
                third, third, third, third, fourth, fourth, fourth, fourth);
            clipping = Vector256.Create(thresholds.Clipping(first), thresholds.Clipping(first),
                thresholds.Clipping(first), thresholds.Clipping(first), thresholds.Clipping(second),
                thresholds.Clipping(second), thresholds.Clipping(second), thresholds.Clipping(second),
                thresholds.Clipping(third), thresholds.Clipping(third), thresholds.Clipping(third),
                thresholds.Clipping(third), thresholds.Clipping(fourth), thresholds.Clipping(fourth),
                thresholds.Clipping(fourth), thresholds.Clipping(fourth));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ExpandStrengths16(uint groups, in H264DeblockingThresholds thresholds,
            out Vector256<short> expanded, out Vector256<short> clipping)
        {
            short first = (byte)groups;
            short second = (byte)(groups >> 8);
            short third = (byte)(groups >> 16);
            short fourth = (byte)(groups >> 24);
            expanded = Vector256.Create(first, first, first, first, second, second, second, second,
                third, third, third, third, fourth, fourth, fourth, fourth);
            clipping = Vector256.Create(thresholds.Clipping(first), thresholds.Clipping(first),
                thresholds.Clipping(first), thresholds.Clipping(first), thresholds.Clipping(second),
                thresholds.Clipping(second), thresholds.Clipping(second), thresholds.Clipping(second),
                thresholds.Clipping(third), thresholds.Clipping(third), thresholds.Clipping(third),
                thresholds.Clipping(third), thresholds.Clipping(fourth), thresholds.Clipping(fourth),
                thresholds.Clipping(fourth), thresholds.Clipping(fourth));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Samples ReadHorizontal16(ReadOnlySpan<byte> pixels, int position, int stride)
        {
            return new()
            {
                P3 = ReadRow16(pixels, position - 4 * stride),
                P2 = ReadRow16(pixels, position - 3 * stride),
                P1 = ReadRow16(pixels, position - 2 * stride),
                P0 = ReadRow16(pixels, position - stride),
                Q0 = ReadRow16(pixels, position),
                Q1 = ReadRow16(pixels, position + stride),
                Q2 = ReadRow16(pixels, position + 2 * stride),
                Q3 = ReadRow16(pixels, position + 3 * stride)
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<short> ReadRow16(ReadOnlySpan<byte> pixels, int position)
        {
            ref byte start = ref MemoryMarshal.GetReference(pixels);
            Vector128<byte> row = Vector128.LoadUnsafe(ref start, (nuint)position);
            return Vector256.Create(Vector128.WidenLower(row).AsInt16(), Vector128.WidenUpper(row).AsInt16());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Samples ReadVertical16(ReadOnlySpan<byte> pixels, int position, int stride)
        {
            ByteTranspose8x8.ReadColumns(pixels, position - 4, stride, out Vector128<byte> first,
                out Vector128<byte> second, out Vector128<byte> third, out Vector128<byte> fourth);
            ByteTranspose8x8.ReadColumns(pixels, position + 8 * stride - 4, stride, out Vector128<byte> nextFirst,
                out Vector128<byte> nextSecond, out Vector128<byte> nextThird, out Vector128<byte> nextFourth);
            return new()
            {
                P3 = Join(first, nextFirst, lower: true),
                P2 = Join(first, nextFirst, lower: false),
                P1 = Join(second, nextSecond, lower: true),
                P0 = Join(second, nextSecond, lower: false),
                Q0 = Join(third, nextThird, lower: true),
                Q1 = Join(third, nextThird, lower: false),
                Q2 = Join(fourth, nextFourth, lower: true),
                Q3 = Join(fourth, nextFourth, lower: false)
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<short> Join(Vector128<byte> first, Vector128<byte> second, bool lower)
        {
            Vector128<short> firstHalf = (lower ? Vector128.WidenLower(first) : Vector128.WidenUpper(first)).AsInt16();
            Vector128<short> secondHalf = (lower ? Vector128.WidenLower(second) : Vector128.WidenUpper(second)).AsInt16();
            return Vector256.Create(firstHalf, secondHalf);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteHorizontal16(Span<byte> pixels, int position, int stride, in Samples samples)
        {
            WriteRow16(pixels, position - 3 * stride, samples.P2);
            WriteRow16(pixels, position - 2 * stride, samples.P1);
            WriteRow16(pixels, position - stride, samples.P0);
            WriteRow16(pixels, position, samples.Q0);
            WriteRow16(pixels, position + stride, samples.Q1);
            WriteRow16(pixels, position + 2 * stride, samples.Q2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteRow16(Span<byte> pixels, int position, Vector256<short> values)
        {
            Write8(pixels, position, values.GetLower());
            Write8(pixels, position + 8, values.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteVertical16(Span<byte> pixels, int position, int stride, in Samples samples)
        {
            WriteVerticalGroup(pixels, position, stride, samples.P3.GetLower(), samples.P2.GetLower(),
                samples.P1.GetLower(), samples.P0.GetLower(), samples.Q0.GetLower(), samples.Q1.GetLower(),
                samples.Q2.GetLower(), samples.Q3.GetLower());
            WriteVerticalGroup(pixels, position + 8 * stride, stride, samples.P3.GetUpper(), samples.P2.GetUpper(),
                samples.P1.GetUpper(), samples.P0.GetUpper(), samples.Q0.GetUpper(), samples.Q1.GetUpper(),
                samples.Q2.GetUpper(), samples.Q3.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteVerticalGroup(Span<byte> pixels, int position, int stride,
            Vector128<short> p3, Vector128<short> p2, Vector128<short> p1, Vector128<short> p0,
            Vector128<short> q0, Vector128<short> q1, Vector128<short> q2, Vector128<short> q3)
        {
            ByteTranspose8x8.WriteColumns(pixels, position - 4, stride,
                Sse2.PackUnsignedSaturate(p3, q0),
                Sse2.PackUnsignedSaturate(p2, q1),
                Sse2.PackUnsignedSaturate(p1, q2),
                Sse2.PackUnsignedSaturate(p0, q3));
        }

        private struct Samples
        {
            public Vector256<short> P3;
            public Vector256<short> P2;
            public Vector256<short> P1;
            public Vector256<short> P0;
            public Vector256<short> Q0;
            public Vector256<short> Q1;
            public Vector256<short> Q2;
            public Vector256<short> Q3;
        }
    }
}
