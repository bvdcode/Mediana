// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8LoopFilterVector
    {
        internal static void Apply(Span<byte> pixels, int position, int step, int along, int limit, int inner, int hev,
            bool macroblock, bool simple)
        {
            bool horizontal = along == 1;
            Vp8LoopFilterSamples samples = horizontal ? ReadHorizontal(pixels, position, step, simple)
                : ReadVertical(pixels, position, along);
            if (!Filter(ref samples, limit, inner, hev, macroblock, simple))
            {
                return;
            }
            if (horizontal)
            {
                WriteHorizontal(pixels, position, step, samples, macroblock, simple);
            }
            else
            {
                ByteTranspose8x8.WriteColumns(pixels, position - 4, along,
                    Sse2.PackUnsignedSaturate(samples.P3, samples.Q0), Sse2.PackUnsignedSaturate(samples.P2, samples.Q1),
                    Sse2.PackUnsignedSaturate(samples.P1, samples.Q2), Sse2.PackUnsignedSaturate(samples.P0, samples.Q3));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Filter(ref Vp8LoopFilterSamples samples, int limit, int inner, int hev, bool macroblock, bool simple)
        {
            Vector128<short> separation = samples.Q0 - samples.P0;
            Vector128<short> outer = samples.P1 - samples.Q1;
            if ((separation | outer) == Vector128<short>.Zero)
            {
                return false;
            }
            Vector128<short> boundary = (Vector128.Abs(separation) << 1) + (Vector128.Abs(outer) >> 1);
            Vector128<short> enabled = Vector128.LessThanOrEqual(boundary, Vector128.Create((short)limit));
            if (enabled.ExtractMostSignificantBits() == 0)
            {
                return false;
            }

            if (simple)
            {
                ApplyNarrow(ref samples, Clamp(Clamp(outer) + 3 * separation) & enabled);
                return true;
            }

            Vector128<short> near = MaximumDifference(samples.P1, samples.P0, samples.Q1, samples.Q0);
            Vector128<short> middle = MaximumDifference(samples.P2, samples.P1, samples.Q2, samples.Q1);
            Vector128<short> far = MaximumDifference(samples.P3, samples.P2, samples.Q3, samples.Q2);
            Vector128<short> variance = Vector128.Max(near, Vector128.Max(middle, far));
            enabled &= Vector128.LessThanOrEqual(variance, Vector128.Create((short)inner));
            if (enabled.ExtractMostSignificantBits() == 0)
            {
                return false;
            }

            Vector128<short> highVariance = Vector128.GreaterThan(near, Vector128.Create((short)hev));
            Vector128<short> outside = Clamp(outer);
            if (macroblock)
            {
                Vector128<short> value = Clamp(outside + 3 * separation) & enabled;
                ApplyNarrow(ref samples, value & highVariance);
                ApplyWide(ref samples, value & ~highVariance);
            }
            else
            {
                Vector128<short> value = Clamp((outside & highVariance) + 3 * separation) & enabled;
                Vector128<short> first = ApplyNarrow(ref samples, value);
                Vector128<short> change = ((first + Vector128.Create((short)1)) >> 1) & ~highVariance;
                samples.P1 += change;
                samples.Q1 -= change;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> ApplyNarrow(ref Vp8LoopFilterSamples samples, Vector128<short> value)
        {
            Vector128<short> first = Clamp(value + Vector128.Create((short)4)) >> 3;
            Vector128<short> second = Clamp(value + Vector128.Create((short)3)) >> 3;
            samples.P0 += second;
            samples.Q0 -= first;
            return first;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyWide(ref Vp8LoopFilterSamples samples, Vector128<short> value)
        {
            Vector128<short> rounding = Vector128.Create((short)63);
            Vector128<short> near = (value * 27 + rounding) >> 7;
            Vector128<short> middle = (value * 18 + rounding) >> 7;
            Vector128<short> far = (value * 9 + rounding) >> 7;
            samples.P0 += near;
            samples.Q0 -= near;
            samples.P1 += middle;
            samples.Q1 -= middle;
            samples.P2 += far;
            samples.Q2 -= far;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> MaximumDifference(Vector128<short> a, Vector128<short> b, Vector128<short> c,
            Vector128<short> d) => Vector128.Max(Vector128.Abs(a - b), Vector128.Abs(c - d));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Clamp(Vector128<short> value) =>
            Vector128.Min(Vector128.Max(value, Vector128.Create((short)-128)), Vector128.Create((short)127));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vp8LoopFilterSamples ReadVertical(ReadOnlySpan<byte> pixels, int position, int stride)
        {
            ByteTranspose8x8.ReadColumns(pixels, position - 4, stride, out Vector128<byte> first,
                out Vector128<byte> second, out Vector128<byte> third, out Vector128<byte> fourth);
            return new()
            {
                P3 = Vector128.WidenLower(first).AsInt16(),
                P2 = Vector128.WidenUpper(first).AsInt16(),
                P1 = Vector128.WidenLower(second).AsInt16(),
                P0 = Vector128.WidenUpper(second).AsInt16(),
                Q0 = Vector128.WidenLower(third).AsInt16(),
                Q1 = Vector128.WidenUpper(third).AsInt16(),
                Q2 = Vector128.WidenLower(fourth).AsInt16(),
                Q3 = Vector128.WidenUpper(fourth).AsInt16(),
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vp8LoopFilterSamples ReadHorizontal(ReadOnlySpan<byte> pixels, int position, int stride, bool simple)
        {
            return new()
            {
                P3 = simple ? default : Read8(pixels, position - 4 * stride),
                P2 = simple ? default : Read8(pixels, position - 3 * stride),
                P1 = Read8(pixels, position - 2 * stride),
                P0 = Read8(pixels, position - stride),
                Q0 = Read8(pixels, position),
                Q1 = Read8(pixels, position + stride),
                Q2 = simple ? default : Read8(pixels, position + 2 * stride),
                Q3 = simple ? default : Read8(pixels, position + 3 * stride),
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteHorizontal(Span<byte> pixels, int position, int stride, in Vp8LoopFilterSamples samples,
            bool macroblock, bool simple)
        {
            Write8(pixels, position - stride, samples.P0);
            Write8(pixels, position, samples.Q0);
            if (!simple)
            {
                Write8(pixels, position - 2 * stride, samples.P1);
                Write8(pixels, position + stride, samples.Q1);
                if (macroblock)
                {
                    Write8(pixels, position - 3 * stride, samples.P2);
                    Write8(pixels, position + 2 * stride, samples.Q2);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Read8(ReadOnlySpan<byte> pixels, int offset)
        {
            Vector64<byte> row = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(pixels.Slice(offset, Vector64<byte>.Count)));
            return Vector128.WidenLower(row.ToVector128Unsafe()).AsInt16();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write8(Span<byte> pixels, int offset, Vector128<short> values)
        {
            Vector128<byte> bytes;
            if (Sse2.IsSupported)
            {
                bytes = Sse2.PackUnsignedSaturate(values, Vector128<short>.Zero);
            }
            else
            {
                Vector128<short> clipped = Vector128.Min(Vector128.Max(values, Vector128<short>.Zero), Vector128.Create((short)255));
                bytes = Vector128.Narrow(clipped.AsUInt16(), Vector128<ushort>.Zero);
            }
            bytes.GetLower().StoreUnsafe(ref MemoryMarshal.GetReference(pixels.Slice(offset, Vector64<byte>.Count)));
        }
    }
}
