// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcInterpolation
    {
        private static readonly HevcInterpolationTaps[] Luma =
        [
            new(0, 0, 0, 64, 0, 0, 0, 0),
            new(-1, 4, -10, 58, 17, -5, 1, 0),
            new(-1, 4, -11, 40, 40, -11, 4, -1),
            new(0, 1, -5, 17, 58, -10, 4, -1)
        ];
        private static readonly HevcInterpolationTaps[] Chroma =
        [
            new(0, 64, 0, 0), new(-2, 58, 10, -2), new(-4, 54, 16, -2), new(-6, 46, 28, -4),
            new(-4, 36, 36, -4), new(-4, 28, 46, -6), new(-2, 16, 54, -4), new(-2, 10, 58, -2)
        ];

        public static int GetWorkingSampleCount(int width, int height, bool chroma)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            int extra = chroma ? 3 : 7;
            return checked(width * (height + extra) + width + extra);
        }

        /// <summary>Produces unrounded prediction values for byte or narrow word samples. Source coordinates are full samples.
        /// Luma fractions are quarters, chroma fractions are eighths. Working and output spans must be disjoint.</summary>
        public static void Predict<TSample, TFormat>(ReadOnlySamplePlaneView<TSample> source, int sourceX, int sourceY,
            int fractionX, int fractionY, bool chroma, int bitDepth, int width, int height,
            Span<int> output, Span<short> working)
            where TSample : unmanaged
            where TFormat : struct, ISampleFormat<TSample> =>
            Predict<TSample, TFormat, short>(source, sourceX, sourceY, fractionX, fractionY, chroma, bitDepth, width, height, output, working);

        public static void PredictWide(ReadOnlySamplePlaneView<ushort> source, int sourceX, int sourceY,
            int fractionX, int fractionY, bool chroma, int bitDepth, int width, int height, Span<int> output, Span<int> working) =>
            Predict<ushort, WordSampleFormat, int>(source, sourceX, sourceY, fractionX, fractionY, chroma, bitDepth, width, height, output, working);

        private static void Predict<TSample, TFormat, TWorking>(ReadOnlySamplePlaneView<TSample> source, int sourceX, int sourceY,
            int fractionX, int fractionY, bool chroma, int bitDepth, int width, int height, Span<int> output, Span<TWorking> working)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
            where TWorking : unmanaged, IBinaryInteger<TWorking>
        {
            int count = GetWorkingSampleCount(width, height, chroma);
            if (!HevcSamplePrecision.IsSupported(bitDepth) || (typeof(TWorking) == typeof(short) && bitDepth > 12))
            {
                throw new ArgumentOutOfRangeException(nameof(bitDepth));
            }
            int phases = chroma ? 8 : 4;
            if ((uint)fractionX >= phases || (uint)fractionY >= phases) { throw new ArgumentOutOfRangeException(nameof(fractionX)); }
            output = output[..checked(width * height)]; working = working[..count];
            ReadOnlySpan<byte> outputBytes = MemoryMarshal.AsBytes(output);
            ReadOnlySpan<byte> workingBytes = MemoryMarshal.AsBytes(working);
            if (outputBytes.Overlaps(workingBytes)) { throw new ArgumentException("HEVC interpolation working storage overlaps its output.", nameof(working)); }
            ReadOnlySpan<byte> referenceBytes = MemoryMarshal.AsBytes(source.Samples);
            if (outputBytes.Overlaps(referenceBytes) || workingBytes.Overlaps(referenceBytes))
            {
                throw new ArgumentException("HEVC interpolation output overlaps its reference samples.", nameof(output));
            }
            if ((fractionX | fractionY) == 0)
            {
                ReadRows<TSample, TFormat, int>(source, sourceX, sourceY, width, height, HevcSamplePrecision.PredictionShift(bitDepth), output);
                return;
            }
            HevcInterpolationTaps[] filters = chroma ? Chroma : Luma;
            HevcInterpolationTaps horizontal = filters[fractionX], vertical = filters[fractionY];
            int taps = horizontal.Length, margin = taps / 2 - 1;
            int horizontalShift = Math.Min(4, bitDepth - 8);
            int rows = height + taps - 1;
            int intermediateCount = checked(rows * width);
            Span<TWorking> expanded = working[intermediateCount..];
            if (fractionY == 0)
            {
                FilterRows<TSample, TFormat, TWorking, int>(source, (long)sourceX - margin, sourceY,
                    width, height, horizontal, horizontalShift, bitDepth, expanded, output);
                return;
            }

            Span<TWorking> intermediate = working[..intermediateCount];
            long firstY = (long)sourceY - margin;
            int verticalShift;
            if (fractionX == 0)
            {
                if ((typeof(TWorking) == typeof(short) || bitDepth < 16) &&
                    TryFilterVertical<TSample>(source, sourceX, firstY, width, height, rows, vertical, horizontalShift, output))
                {
                    return;
                }
                // Moving the integer-axis scale after the sum is exact.
                ReadRows<TSample, TFormat, TWorking>(source, sourceX, firstY, width, rows, 0, intermediate);
                verticalShift = horizontalShift;
            }
            else
            {
                // The largest positive tap sum is 88. Even at 12 bits, (88 * 4095) >> 4 fits a signed short.
                FilterRows<TSample, TFormat, TWorking, TWorking>(source, (long)sourceX - margin, firstY,
                    width, rows, horizontal, horizontalShift, bitDepth, expanded, intermediate);
                verticalShift = 6;
            }
            for (int y = 0; y < height; y++)
            {
                HevcInterpolationFilter.Apply<TWorking, int>(intermediate[(y * width)..], width, vertical, verticalShift, output.Slice(y * width, width));
            }
        }

        private static void FilterRows<TSample, TFormat, TWorking, TOutput>(ReadOnlySamplePlaneView<TSample> source, long x, long y,
            int width, int height, HevcInterpolationTaps taps, int shift, int bitDepth, Span<TWorking> expanded, Span<TOutput> output)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
            where TWorking : unmanaged, IBinaryInteger<TWorking>
            where TOutput : unmanaged, IBinaryInteger<TOutput>
        {
            bool interior = x >= 0 && x <= source.Width - expanded.Length;
            if (interior && typeof(TSample) == typeof(byte) && HevcByteInterpolationFilter.IsSupported && shift == 0)
            {
                for (int row = 0; row < height; row++)
                {
                    ReadOnlySpan<TSample> samples = source.Row(Clamp(y + row, source.Height));
                    HevcByteInterpolationFilter.Apply(MemoryMarshal.AsBytes(samples)[(int)x..], 1, taps, output.Slice(row * width, width));
                }
                return;
            }
            if (interior && typeof(TSample) == typeof(ushort) && bitDepth < 16)
            {
                for (int row = 0; row < height; row++)
                {
                    ReadOnlySpan<TSample> samples = source.Row(Clamp(y + row, source.Height));
                    HevcInterpolationFilter.Apply(MemoryMarshal.Cast<TSample, short>(samples)[(int)x..],
                        1, taps, shift, output.Slice(row * width, width));
                }
                return;
            }
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<TSample> samples = source.Row(Clamp(y + row, source.Height));
                ExpandRow<TSample, TFormat, TWorking>(samples, x, 0, expanded);
                HevcInterpolationFilter.Apply<TWorking, TOutput>(expanded, 1, taps, shift, output.Slice(row * width, width));
            }
        }

        private static bool TryFilterVertical<T>(ReadOnlySamplePlaneView<T> source, int x, long y, int width,
            int height, int rows, HevcInterpolationTaps taps, int shift, Span<int> output) where T : unmanaged
        {
            if (x < 0 || x > source.Width - width || y < 0 || y > source.Height - rows)
            {
                return false;
            }
            int start = checked((int)y * source.Width + x);
            if (typeof(T) == typeof(byte) && HevcByteInterpolationFilter.IsSupported && shift == 0)
            {
                ReadOnlySpan<byte> pixels = MemoryMarshal.AsBytes(source.Samples);
                for (int row = 0; row < height; row++)
                {
                    HevcByteInterpolationFilter.Apply(pixels[(start + row * source.Width)..], source.Width, taps, output.Slice(row * width, width));
                }
                return true;
            }
            if (typeof(T) == typeof(ushort))
            {
                ReadOnlySpan<short> pixels = MemoryMarshal.Cast<T, short>(source.Samples);
                for (int row = 0; row < height; row++)
                {
                    HevcInterpolationFilter.Apply(pixels[(start + row * source.Width)..], source.Width, taps, shift, output.Slice(row * width, width));
                }
                return true;
            }
            return false;
        }

        private static void ReadRows<TSample, TFormat, T>(ReadOnlySamplePlaneView<TSample> source, long x, long y,
            int width, int height, int shift, Span<T> output)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
            where T : unmanaged, IBinaryInteger<T>
        {
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<TSample> samples = source.Row(Clamp(y + row, source.Height));
                ExpandRow<TSample, TFormat, T>(samples, x, shift, output.Slice(row * width, width));
            }
        }

        private static void ExpandRow<TSample, TFormat, T>(ReadOnlySpan<TSample> source, long start, int shift, Span<T> output)
            where TSample : unmanaged where TFormat : struct, ISampleFormat<TSample>
            where T : unmanaged, IBinaryInteger<T>
        {
            TFormat format = default;
            int first = (int)Math.Clamp(-start, 0, output.Length);
            int end = (int)Math.Clamp(source.Length - start, first, output.Length);
            if (first > 0)
            {
                output[..first].Fill(T.CreateTruncating(format.Read(source[0]) << shift));
            }
            if (first < end)
            {
                ReadOnlySpan<TSample> pixels = source.Slice((int)(start + first), end - first);
                Span<T> destination = output[first..end];
                int column = 0;
                if (Vector128.IsHardwareAccelerated && (typeof(TSample) == typeof(byte) || typeof(TSample) == typeof(ushort)))
                {
                    ref TSample input = ref MemoryMarshal.GetReference(pixels);
                    ref T result = ref MemoryMarshal.GetReference(destination);
                    for (; column <= destination.Length - Vector128<short>.Count; column += Vector128<short>.Count)
                    {
                        Vector128<ushort> samples = ReadEight(ref Unsafe.Add(ref input, column));
                        if (typeof(T) == typeof(short))
                        {
                            (samples << shift).AsInt16().StoreUnsafe(ref Unsafe.As<T, short>(ref result), (nuint)column);
                        }
                        else
                        {
                            HevcInterpolationFilter.StoreEight(ref result, column,
                                Vector128.WidenLower(samples).AsInt32() << shift, Vector128.WidenUpper(samples).AsInt32() << shift);
                        }
                    }
                }
                for (; column < destination.Length; column++)
                {
                    destination[column] = T.CreateTruncating(format.Read(pixels[column]) << shift);
                }
            }
            if (end < output.Length)
            {
                output[end..].Fill(T.CreateTruncating(format.Read(source[^1]) << shift));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> ReadEight<T>(ref T samples) where T : unmanaged
        {
            if (typeof(T) == typeof(byte))
            {
                Vector64<byte> bytes = Vector64.LoadUnsafe(ref Unsafe.As<T, byte>(ref samples));
                return Vector128.WidenLower(bytes.ToVector128Unsafe());
            }
            return Vector128.LoadUnsafe(ref Unsafe.As<T, ushort>(ref samples));
        }

        private static int Clamp(long coordinate, int size) => (int)Math.Clamp(coordinate, 0, size - 1);
    }
}
