// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264HighPrecisionInterpolation
    {
        private static void LumaEight(ReadOnlySpan<ushort> patch, int stride, int dx, int dy, int height,
            int outputStride, Span<ushort> output, int maximum)
        {
            if ((uint)dx > 3 || (uint)dy > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(dx));
            }
            Vector256<int> limit = Vector256.Create(maximum);
            if (dx != 0 && dy != 0 && (dx == 2 || dy == 2))
            {
                DiagonalEight(patch, stride, dx, dy, height, outputStride, output, limit);
                return;
            }
            int origin = 2 * stride + 2;
            int integer = origin + (dy >> 1) * stride + (dx >> 1);
            int horizontal = (2 + (dy >> 1)) * stride;
            int vertical = 2 + (dx >> 1);
            for (int row = 0; row < height; row++)
            {
                int start = row * stride;
                Vector256<int> value;
                if (dx == 0 && dy == 0)
                {
                    value = ReadEight(patch, start + origin);
                }
                else if (dx != 0 && dy != 0)
                {
                    Vector256<int> a = Half(SixTap(patch, start + horizontal, 1), limit);
                    Vector256<int> b = Half(SixTap(patch, start + vertical, stride), limit);
                    value = Average(a, b);
                }
                else
                {
                    value = dx != 0
                        ? Half(SixTap(patch, start + horizontal, 1), limit)
                        : Half(SixTap(patch, start + vertical, stride), limit);
                    if ((dx | dy) != 2)
                    {
                        value = Average(value, ReadEight(patch, start + integer));
                    }
                }
                StoreEight(output[(row * outputStride)..], value);
            }
        }

        private static void DiagonalEight(ReadOnlySpan<ushort> patch, int stride, int dx, int dy, int height,
            int outputStride, Span<ushort> output, Vector256<int> limit)
        {
            // Keep unrounded horizontal sums in a sliding window for the second six-tap pass.
            Vector256<int> a = SixTap(patch, 0, 1);
            Vector256<int> b = SixTap(patch, stride, 1);
            Vector256<int> c = SixTap(patch, 2 * stride, 1);
            Vector256<int> d = SixTap(patch, 3 * stride, 1);
            Vector256<int> e = SixTap(patch, 4 * stride, 1);
            for (int row = 0; row < height; row++)
            {
                Vector256<int> f = SixTap(patch, (row + 5) * stride, 1);
                Vector256<int> sum = SixTap(a, b, c, d, e, f);
                Vector256<int> value = Vector256.Clamp((sum + Vector256.Create(512)) >> 10, Vector256<int>.Zero, limit);
                if (dx != 2)
                {
                    value = Average(value, Half(SixTap(patch, row * stride + 2 + (dx >> 1), stride), limit));
                }
                else if (dy != 2)
                {
                    value = Average(value, Half(dy == 1 ? c : d, limit));
                }
                StoreEight(output[(row * outputStride)..], value);
                a = b;
                b = c;
                c = d;
                d = e;
                e = f;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> SixTap(ReadOnlySpan<ushort> samples, int offset, int step) =>
            SixTap(ReadEight(samples, offset), ReadEight(samples, offset + step), ReadEight(samples, offset + 2 * step),
                ReadEight(samples, offset + 3 * step), ReadEight(samples, offset + 4 * step), ReadEight(samples, offset + 5 * step));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> SixTap(Vector256<int> a, Vector256<int> b, Vector256<int> c,
            Vector256<int> d, Vector256<int> e, Vector256<int> f)
        {
            Vector256<int> middle = ((c + d) << 2) - (b + e);
            return a + f + middle + (middle << 2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Half(Vector256<int> sum, Vector256<int> limit) =>
            Vector256.Clamp((sum + Vector256.Create(16)) >> 5, Vector256<int>.Zero, limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Average(Vector256<int> a, Vector256<int> b) =>
            (a + b + Vector256<int>.One) >> 1;

        private static void ChromaEight(ReadOnlySpan<ushort> patch, int stride, int dx, int dy,
            int height, int outputStride, Span<ushort> output)
        {
            Vector256<int> top = BlendRow(patch, 0, dx);
            for (int row = 0; row < height; row++)
            {
                Vector256<int> bottom = BlendRow(patch, (row + 1) * stride, dx);
                Vector256<int> sum = (top << 3) + (bottom - top) * dy;
                StoreEight(output[(row * outputStride)..], (sum + Vector256.Create(32)) >> 6);
                top = bottom;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> BlendRow(ReadOnlySpan<ushort> patch, int offset, int dx)
        {
            Vector256<int> left = ReadEight(patch, offset);
            return (left << 3) + (ReadEight(patch, offset + 1) - left) * dx;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> ReadEight(ReadOnlySpan<ushort> samples, int start) =>
            Avx2.ConvertToVector256Int32(Vector128.Create(samples.Slice(start, 8)));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreEight(Span<ushort> output, Vector256<int> value) =>
            Sse41.PackUnsignedSaturate(value.GetLower(), value.GetUpper()).CopyTo(output);
    }
}
