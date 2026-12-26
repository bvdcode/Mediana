// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal static class Av1SubpixelConvolution
    {
        internal static void Horizontal<T>(ReadOnlySpan<T> source, Span<int> output, int position,
            int step, int filter, Av1InterpolationKernel kernel, int shift) where T : unmanaged, IBinaryInteger<T>
        {
            int rounding = 1 << (shift - 1);
            if (step != Av1InterpolationKernel.UnitStep)
            {
                HorizontalScaled(source, output, position, step, filter, shift, rounding);
                return;
            }

            ReadOnlySpan<short> coefficients = kernel.Coefficients;
            int start = (position >> Av1InterpolationKernel.PositionBits) + kernel.Offset;
            int firstInterior = Math.Clamp(-start, 0, output.Length);
            int endInterior = Math.Clamp(source.Length - start - coefficients.Length + 1, firstInterior, output.Length);
            for (int column = 0; column < firstInterior; column++)
            {
                output[column] = (ClampedSum(source, start + column, coefficients) + rounding) >> shift;
            }

            int next = firstInterior;
            next = HorizontalInterior(source, output, start, next, endInterior, coefficients, shift, rounding);
            for (; next < output.Length; next++)
            {
                output[next] = (ClampedSum(source, start + next, coefficients) + rounding) >> shift;
            }
        }

        private static void HorizontalScaled<T>(ReadOnlySpan<T> source, Span<int> output, int position,
            int step, int filter, int shift, int rounding) where T : unmanaged, IBinaryInteger<T>
        {
            for (int column = 0; column < output.Length; column++, position += step)
            {
                Av1InterpolationKernel scaled = new(filter, position);
                int first = (position >> Av1InterpolationKernel.PositionBits) + scaled.Offset;
                output[column] = (ClampedSum(source, first, scaled.Coefficients) + rounding) >> shift;
            }
        }

        private static int HorizontalInterior<T>(ReadOnlySpan<T> source, Span<int> output, int start,
            int column, int end, ReadOnlySpan<short> coefficients, int shift, int rounding)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (Vector128.IsHardwareAccelerated && typeof(T) == typeof(byte))
            {
                return HorizontalBytes(MemoryMarshal.AsBytes(source), output, start, column, end, coefficients, shift);
            }
            if (Vector128.IsHardwareAccelerated && typeof(T) == typeof(ushort))
            {
                return HorizontalWords(MemoryMarshal.Cast<T, ushort>(source), output, start, column, end, coefficients, shift);
            }
            for (; column < end; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    sum += coefficients[tap] * int.CreateTruncating(source[start + column + tap]);
                }
                output[column] = (sum + rounding) >> shift;
            }
            return column;
        }

        internal static void Vertical(ReadOnlySpan<int> input, Span<int> output, int firstRow, ReadOnlySpan<short> coefficients)
        {
            int width = output.Length;
            int ringMask = Av1InterpolationKernel.MaximumTaps - 1;
            int column = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                ref int source = ref MemoryMarshal.GetReference(input);
                ref int destination = ref MemoryMarshal.GetReference(output);
                for (; column <= width - Vector128<int>.Count; column += Vector128<int>.Count)
                {
                    Vector128<int> sum = Vector128<int>.Zero;
                    for (int tap = 0; tap < coefficients.Length; tap++)
                    {
                        int row = (firstRow + tap) & ringMask;
                        sum += Vector128.LoadUnsafe(ref source, (nuint)(row * width + column)) * coefficients[tap];
                    }
                    sum.StoreUnsafe(ref destination, (nuint)column);
                }
            }
            for (; column < width; column++)
            {
                int sum = 0;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    int row = (firstRow + tap) & ringMask;
                    sum += coefficients[tap] * input[row * width + column];
                }
                output[column] = sum;
            }
        }

        private static int ClampedSum<T>(ReadOnlySpan<T> source, int start, ReadOnlySpan<short> coefficients)
            where T : unmanaged, IBinaryInteger<T>
        {
            int sum = 0;
            for (int tap = 0; tap < coefficients.Length; tap++)
            {
                sum += coefficients[tap] * int.CreateTruncating(source[Math.Clamp(start + tap, 0, source.Length - 1)]);
            }
            return sum;
        }

        private static int HorizontalBytes(ReadOnlySpan<byte> source, Span<int> output, int start,
            int column, int end, ReadOnlySpan<short> coefficients, int shift)
        {
            ref byte pixels = ref MemoryMarshal.GetReference(source);
            ref int destination = ref MemoryMarshal.GetReference(output);
            int vectorShift = shift - 1;
            Vector128<short> rounding = Vector128.Create((short)(1 << (vectorShift - 1)));
            for (; column <= end - Vector128<short>.Count; column += Vector128<short>.Count)
            {
                // The AV1 taps are even. Their halved positive sum fits in a signed lane for byte samples.
                Vector128<short> sum = rounding;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    Vector64<byte> bytes = Vector64.LoadUnsafe(ref pixels, (nuint)(start + column + tap));
                    Vector128<short> samples = Vector128.WidenLower(bytes.ToVector128Unsafe()).AsInt16();
                    sum += samples * (short)(coefficients[tap] >> 1);
                }
                sum >>= vectorShift;
                Vector128.WidenLower(sum).StoreUnsafe(ref destination, (nuint)column);
                Vector128.WidenUpper(sum).StoreUnsafe(ref destination, (nuint)(column + Vector128<int>.Count));
            }
            return column;
        }

        private static int HorizontalWords(ReadOnlySpan<ushort> source, Span<int> output, int start,
            int column, int end, ReadOnlySpan<short> coefficients, int shift)
        {
            ref ushort pixels = ref MemoryMarshal.GetReference(source);
            ref int destination = ref MemoryMarshal.GetReference(output);
            Vector128<int> rounding = Vector128.Create(1 << (shift - 1));
            for (; column <= end - Vector128<int>.Count; column += Vector128<int>.Count)
            {
                Vector128<int> sum = rounding;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    Vector64<ushort> words = Vector64.LoadUnsafe(ref pixels, (nuint)(start + column + tap));
                    Vector128<int> samples = Vector128.WidenLower(words.ToVector128Unsafe()).AsInt32();
                    sum += samples * coefficients[tap];
                }
                (sum >> shift).StoreUnsafe(ref destination, (nuint)column);
            }
            return column;
        }
    }
}
