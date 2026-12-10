// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcInterpolation
    {
        private static readonly int[][] Luma =
        [
            [0, 0, 0, 64, 0, 0, 0, 0],
            [-1, 4, -10, 58, 17, -5, 1, 0],
            [-1, 4, -11, 40, 40, -11, 4, -1],
            [0, 1, -5, 17, 58, -10, 4, -1]
        ];
        private static readonly int[][] Chroma =
        [
            [0, 64, 0, 0], [-2, 58, 10, -2], [-4, 54, 16, -2], [-6, 46, 28, -4],
            [-4, 36, 36, -4], [-4, 28, 46, -6], [-2, 16, 54, -4], [-2, 10, 58, -2]
        ];

        public static int GetWorkingSampleCount(int width, int height, bool chroma)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            int extra = chroma ? 3 : 7;
            return checked(width * (height + extra) + width + extra);
        }

        /// <summary>Produces unrounded fourteen-bit prediction values; source coordinates are full samples.
        /// Luma fractions are quarters, chroma fractions are eighths. Working and output spans must be disjoint.</summary>
        public static void Predict<TSample, TFormat>(ReadOnlySamplePlaneView<TSample> source, int sourceX, int sourceY,
            int fractionX, int fractionY, bool chroma, int bitDepth, int width, int height,
            Span<int> output, Span<int> working)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample>
        {
            int count = GetWorkingSampleCount(width, height, chroma);
            if (bitDepth is not (8 or 10)) { throw new ArgumentOutOfRangeException(nameof(bitDepth)); }
            int phases = chroma ? 8 : 4;
            if ((uint)fractionX >= phases || (uint)fractionY >= phases) { throw new ArgumentOutOfRangeException(nameof(fractionX)); }
            output = output[..checked(width * height)]; working = working[..count];
            if (output.Overlaps(working)) { throw new ArgumentException("HEVC interpolation working storage overlaps its output.", nameof(working)); }
            if (MemoryMarshal.AsBytes(output).Overlaps(MemoryMarshal.AsBytes(source.Samples)) ||
                MemoryMarshal.AsBytes(working).Overlaps(MemoryMarshal.AsBytes(source.Samples))) { throw new ArgumentException("HEVC interpolation output overlaps its reference samples.", nameof(output)); }
            int headroom = 14 - bitDepth;
            if ((fractionX | fractionY) == 0)
            {
                for (int y = 0; y < height; y++)
                {
                    ReadOnlySpan<TSample> row = source.Row(Clamp((long)sourceY + y, source.Height));
                    ExpandRow<TSample, TFormat>(row, sourceX, headroom, output.Slice(y * width, width));
                }
                return;
            }
            int[][] filters = chroma ? Chroma : Luma;
            ReadOnlySpan<int> horizontal = filters[fractionX], vertical = filters[fractionY];
            int taps = horizontal.Length, margin = taps / 2 - 1;
            int rows = fractionY == 0 ? height : height + taps - 1;
            Span<int> intermediate = fractionY == 0 ? output : working[..checked(rows * width)];
            Span<int> expanded = working.Slice(checked(width * (height + taps - 1)), width + taps - 1);
            int firstY = fractionY == 0 ? 0 : -margin;
            for (int y = 0; y < rows; y++)
            {
                ReadOnlySpan<TSample> row = source.Row(Clamp((long)sourceY + firstY + y, source.Height));
                Span<int> destination = intermediate.Slice(y * width, width);
                if (fractionX == 0)
                {
                    ExpandRow<TSample, TFormat>(row, sourceX, headroom, destination);
                }
                else
                {
                    ExpandRow<TSample, TFormat>(row, (long)sourceX - margin, 0, expanded);
                    Filter(expanded, 1, horizontal, bitDepth - 8, destination);
                }
            }
            if (fractionY == 0) { return; }
            for (int y = 0; y < height; y++)
            {
                Filter(intermediate[(y * width)..], width, vertical, 6, output.Slice(y * width, width));
            }
        }

        private static void ExpandRow<TSample, TFormat>(ReadOnlySpan<TSample> source, long start, int shift, Span<int> output)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
        {
            TFormat format = default;
            int first = (int)Math.Clamp(-start, 0, output.Length);
            int end = (int)Math.Clamp(source.Length - start, first, output.Length);
            if (first > 0)
            {
                output[..first].Fill(format.Read(source[0]) << shift);
            }
            if (first < end)
            {
                ReadOnlySpan<TSample> pixels = source.Slice((int)(start + first), end - first);
                Span<int> destination = output[first..end];
                for (int x = 0; x < destination.Length; x++)
                {
                    destination[x] = format.Read(pixels[x]) << shift;
                }
            }
            if (end < output.Length)
            {
                output[end..].Fill(format.Read(source[^1]) << shift);
            }
        }

        private static void Filter(ReadOnlySpan<int> source, int tapStride, ReadOnlySpan<int> coefficients, int shift, Span<int> output)
        {
            source = source[..checked(output.Length + (coefficients.Length - 1) * tapStride)];
            ref int samples = ref MemoryMarshal.GetReference(source);
            ref int result = ref MemoryMarshal.GetReference(output);
            int x = 0;
            int limit = output.Length - Vector<int>.Count;
            if (Vector.IsHardwareAccelerated && limit >= 0)
            {
                Vector<int> tap0 = new(coefficients[0]);
                Vector<int> tap1 = new(coefficients[1]);
                Vector<int> tap2 = new(coefficients[2]);
                Vector<int> tap3 = new(coefficients[3]);
                if (coefficients.Length == 4)
                {
                    for (; x <= limit; x += Vector<int>.Count)
                    {
                        Vector<int> sum = FilterFour(ref samples, x, tapStride, tap0, tap1, tap2, tap3);
                        (sum >> shift).StoreUnsafe(ref result, (nuint)x);
                    }
                }
                else
                {
                    Vector<int> tap4 = new(coefficients[4]);
                    Vector<int> tap5 = new(coefficients[5]);
                    Vector<int> tap6 = new(coefficients[6]);
                    Vector<int> tap7 = new(coefficients[7]);
                    int second = tapStride * 4;
                    for (; x <= limit; x += Vector<int>.Count)
                    {
                        Vector<int> sum = FilterFour(ref samples, x, tapStride, tap0, tap1, tap2, tap3) +
                            FilterFour(ref samples, x + second, tapStride, tap4, tap5, tap6, tap7);
                        (sum >> shift).StoreUnsafe(ref result, (nuint)x);
                    }
                }
            }
            for (; x < output.Length; x++)
            {
                int sum = 0;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    sum += Unsafe.Add(ref samples, x + tap * tapStride) * coefficients[tap];
                }
                output[x] = sum >> shift;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> FilterFour(ref int samples, int start, int stride,
            Vector<int> tap0, Vector<int> tap1, Vector<int> tap2, Vector<int> tap3)
        {
            return (Vector.LoadUnsafe(ref samples, (nuint)start) * tap0 +
                Vector.LoadUnsafe(ref samples, (nuint)(start + stride)) * tap1) +
                (Vector.LoadUnsafe(ref samples, (nuint)(start + stride * 2)) * tap2 +
                Vector.LoadUnsafe(ref samples, (nuint)(start + stride * 3)) * tap3);
        }

        private static int Clamp(long coordinate, int size) => (int)Math.Clamp(coordinate, 0, size - 1);
    }
}
