// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static partial class H264HighPrecisionInterpolation
    {
        private static void LumaVector(ReadOnlySpan<ushort> patch, int stride, int dx, int dy, int height,
            int outputStride, Span<ushort> output, int maximum)
        {
            if ((uint)dx > 3 || (uint)dy > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(dx));
            }
            Vector<int> limit = Vector.Create(maximum);
            if (dx != 0 && dy != 0 && (dx == 2 || dy == 2))
            {
                DiagonalVector(patch, stride, dx, dy, height, outputStride, output, limit);
                return;
            }
            int origin = 2 * stride + 2;
            int integer = origin + (dy >> 1) * stride + (dx >> 1);
            int horizontal = (2 + (dy >> 1)) * stride;
            int vertical = 2 + (dx >> 1);
            for (int row = 0; row < height; row++)
            {
                int start = row * stride;
                Vector<int> value;
                if (dx == 0 && dy == 0)
                {
                    value = ReadVector(patch, start + origin);
                }
                else if (dx != 0 && dy != 0)
                {
                    Vector<int> a = Half(SixTap(patch, start + horizontal, 1), limit);
                    Vector<int> b = Half(SixTap(patch, start + vertical, stride), limit);
                    value = Average(a, b);
                }
                else
                {
                    value = dx != 0
                        ? Half(SixTap(patch, start + horizontal, 1), limit)
                        : Half(SixTap(patch, start + vertical, stride), limit);
                    if ((dx | dy) != 2)
                    {
                        value = Average(value, ReadVector(patch, start + integer));
                    }
                }
                StoreVector(output[(row * outputStride)..], value);
            }
        }

        private static void DiagonalVector(ReadOnlySpan<ushort> patch, int stride, int dx, int dy, int height,
            int outputStride, Span<ushort> output, Vector<int> limit)
        {
            // Keep unrounded horizontal sums in a sliding window for the second six-tap pass.
            Vector<int> a = SixTap(patch, 0, 1);
            Vector<int> b = SixTap(patch, stride, 1);
            Vector<int> c = SixTap(patch, 2 * stride, 1);
            Vector<int> d = SixTap(patch, 3 * stride, 1);
            Vector<int> e = SixTap(patch, 4 * stride, 1);
            for (int row = 0; row < height; row++)
            {
                Vector<int> f = SixTap(patch, (row + 5) * stride, 1);
                Vector<int> sum = SixTap(a, b, c, d, e, f);
                Vector<int> value = Vector.Clamp((sum + Vector.Create(512)) >> 10, Vector<int>.Zero, limit);
                if (dx != 2)
                {
                    value = Average(value, Half(SixTap(patch, row * stride + 2 + (dx >> 1), stride), limit));
                }
                else if (dy != 2)
                {
                    value = Average(value, Half(dy == 1 ? c : d, limit));
                }
                StoreVector(output[(row * outputStride)..], value);
                a = b;
                b = c;
                c = d;
                d = e;
                e = f;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> SixTap(ReadOnlySpan<ushort> samples, int offset, int step) =>
            SixTap(ReadVector(samples, offset), ReadVector(samples, offset + step), ReadVector(samples, offset + 2 * step),
                ReadVector(samples, offset + 3 * step), ReadVector(samples, offset + 4 * step), ReadVector(samples, offset + 5 * step));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> SixTap(Vector<int> a, Vector<int> b, Vector<int> c,
            Vector<int> d, Vector<int> e, Vector<int> f)
        {
            Vector<int> middle = ((c + d) << 2) - (b + e);
            return a + f + middle + (middle << 2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Half(Vector<int> sum, Vector<int> limit) =>
            Vector.Clamp((sum + Vector.Create(16)) >> 5, Vector<int>.Zero, limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Average(Vector<int> a, Vector<int> b) =>
            (a + b + Vector<int>.One) >> 1;

        private static void ChromaVector(ReadOnlySpan<ushort> patch, int stride, int dx, int dy,
            int height, int outputStride, Span<ushort> output)
        {
            Vector<int> top = BlendRow(patch, 0, dx);
            for (int row = 0; row < height; row++)
            {
                Vector<int> bottom = BlendRow(patch, (row + 1) * stride, dx);
                Vector<int> sum = (top << 3) + (bottom - top) * dy;
                StoreVector(output[(row * outputStride)..], (sum + Vector.Create(32)) >> 6);
                top = bottom;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> BlendRow(ReadOnlySpan<ushort> patch, int offset, int dx)
        {
            Vector<int> left = ReadVector(patch, offset);
            return (left << 3) + (ReadVector(patch, offset + 1) - left) * dx;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> ReadVector(ReadOnlySpan<ushort> samples, int start)
        {
            Vector128<ushort> packed = Vector<int>.Count == 8
                ? Vector128.Create(samples[start..])
                : Vector64.Create(samples[start..]).ToVector128();
            return Vector.AsVectorInt32(Vector.WidenLower(packed.AsVector()));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreVector(Span<ushort> output, Vector<int> value)
        {
            if (Vector<int>.Count == 8)
            {
                Vector256<uint> wide = value.AsVector256().AsUInt32();
                Vector128.Narrow(wide.GetLower(), wide.GetUpper()).CopyTo(output);
                return;
            }
            Vector128.Narrow(value.AsVector128().AsUInt32(), Vector128<uint>.Zero).GetLower().CopyTo(output);
        }
    }
}
