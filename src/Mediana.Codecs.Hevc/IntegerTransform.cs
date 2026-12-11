// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Runtime.CompilerServices;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Hevc
{
    internal static class IntegerTransform
    {
        private static readonly int[] CosineMagnitudes =
        {
            90, 90, 90, 90, 89, 88, 87, 85, 83, 82, 80, 78, 75, 73, 70, 67,
            64, 61, 57, 54, 50, 46, 43, 38, 36, 31, 25, 22, 18, 13, 9, 4, 0
        };

        private static readonly int[] Cosine8 = CreateCosine(8);
        private static readonly int[] Cosine16 = CreateCosine(16);
        private static readonly int[] Cosine32 = CreateCosine(32);

        /// <summary>
        /// Applies the HEVC inverse integer transform to one square coefficient block.
        /// </summary>
        /// <param name="coefficients">Row-major coefficients within the signalled transform range.</param>
        /// <param name="residual">Worker-owned destination of at least size * size integers.</param>
        /// <param name="size">The transform width and height: 4, 8, 16 or 32.</param>
        /// <param name="precision">The coefficient limits and residual shift for the sequence.</param>
        /// <param name="intraLuma">Whether a four-sample luma block requires the inverse sine transform.</param>
        /// <param name="workspace">Scratch storage owned exclusively by the current worker.</param>
        /// <remarks>
        /// The vertical pass rounds by seven bits and clips to the coefficient range.
        /// The horizontal pass rounds by the sequence's residual shift. The
        /// block size and coefficient bounds determine the accumulator width.
        /// Input and destination may overlap because the first pass reads all coefficients.
        /// </remarks>
        public static void Inverse(ReadOnlySpan<int> coefficients, Span<int> residual, int size,
            HevcTransformPrecision precision, bool intraLuma, TransformWorkspace workspace)
        {
            if (size is not (4 or 8 or 16 or 32))
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }
            int count = size * size;
            if ((coefficients.Length < count) || (residual.Length < count))
            {
                throw new ArgumentException("Transform buffers are shorter than the block.");
            }

            if (size == 4)
            {
                IntegerTransform4.Inverse(coefficients, residual, precision, intraLuma, workspace);
                return;
            }

            long maximumSum = size * 90L * -precision.MinimumCoefficient;
            if (maximumSum + Math.Max(64L, 1L << (precision.ResidualShift - 1)) <= int.MaxValue)
            {
                InverseCosine<int>(coefficients, residual, size, precision, workspace);
            }
            else
            {
                InverseCosine<long>(coefficients, residual, size, precision, workspace);
            }
        }

        private static void InverseCosine<T>(ReadOnlySpan<int> coefficients, Span<int> residual, int size,
            HevcTransformPrecision precision, TransformWorkspace workspace) where T : unmanaged, IBinaryInteger<T>
        {
            int minimum = precision.MinimumCoefficient;
            int maximum = precision.MaximumCoefficient;
            (int activeWidth, int activeHeight) = ActiveExtent(coefficients, size, minimum, maximum);

            Span<int> intermediate = workspace.Intermediate.Slice(0, size * size);
            intermediate.Clear();
            ReadOnlySpan<int> matrix = Matrix(size);
            Span<int> column = stackalloc int[32];
            Span<T> sums = stackalloc T[32];
            sums = sums[..size];
            T firstRound = T.CreateTruncating(64);
            for (int x = 0; x < activeWidth; x++)
            {
                for (int frequency = 0; frequency < activeHeight; frequency++)
                {
                    column[frequency] = coefficients[(frequency * size) + x];
                }

                Multiply(column.Slice(0, activeHeight), sums, matrix, size);
                for (int y = 0; y < size; y++)
                {
                    int value = int.CreateTruncating((sums[y] + firstRound) >> 7);
                    intermediate[(y * size) + x] = Math.Clamp(value, minimum, maximum);
                }
            }

            int shift = precision.ResidualShift;
            T offset = T.One << (shift - 1);
            for (int y = 0; y < size; y++)
            {
                Multiply(intermediate.Slice(y * size, activeWidth), sums, matrix, size);
                for (int x = 0; x < size; x++)
                {
                    residual[(y * size) + x] = int.CreateTruncating((sums[x] + offset) >> shift);
                }
            }
        }

        private static void Multiply<T>(ReadOnlySpan<int> input, Span<T> sums, ReadOnlySpan<int> matrix, int size)
            where T : unmanaged, IBinaryInteger<T>
        {
            if (typeof(T) == typeof(int))
            {
                MultiplyNarrow(input, MemoryMarshal.Cast<T, int>(sums), matrix, size);
            }
            else
            {
                MultiplyWide(input, MemoryMarshal.Cast<T, long>(sums), matrix, size);
            }
        }

        private static void MultiplyNarrow(ReadOnlySpan<int> input, Span<int> sums, ReadOnlySpan<int> matrix, int size)
        {
            sums.Clear();
            for (int frequency = 0; frequency < input.Length; frequency++)
            {
                int value = input[frequency];
                if (value == 0)
                {
                    continue;
                }

                ReadOnlySpan<int> basis = matrix.Slice(frequency * size, size);
                Vector<int> factor = new Vector<int>(value);
                Span<Vector<int>> vectorSums = MemoryMarshal.Cast<int, Vector<int>>(sums);
                ReadOnlySpan<Vector<int>> vectorBasis = MemoryMarshal.Cast<int, Vector<int>>(basis);
                for (int vector = 0; vector < vectorSums.Length; vector++)
                {
                    vectorSums[vector] += vectorBasis[vector] * factor;
                }

                for (int position = vectorSums.Length * Vector<int>.Count; position < size; position++)
                {
                    sums[position] += basis[position] * value;
                }
            }
        }

        private static void MultiplyWide(ReadOnlySpan<int> input, Span<long> sums, ReadOnlySpan<int> matrix, int size)
        {
            sums.Clear();
            for (int frequency = 0; frequency < input.Length; frequency++)
            {
                int value = input[frequency];
                if (value == 0) { continue; }

                ReadOnlySpan<int> basis = matrix.Slice(frequency * size, size);
                int position = 0;
                if (Vector.IsHardwareAccelerated)
                {
                    Vector<long> factor = new(value);
                    for (; position <= size - Vector<int>.Count; position += Vector<int>.Count)
                    {
                        Vector.Widen(new Vector<int>(basis[position..]), out Vector<long> lower, out Vector<long> upper);
                        Span<long> low = sums[position..];
                        Span<long> high = sums[(position + Vector<long>.Count)..];
                        (new Vector<long>(low) + lower * factor).CopyTo(low);
                        (new Vector<long>(high) + upper * factor).CopyTo(high);
                    }
                }
                for (; position < size; position++)
                {
                    sums[position] += (long)basis[position] * value;
                }
            }
        }

        private static ReadOnlySpan<int> Matrix(int size)
        {
            switch (size)
            {
                case 8:
                    return Cosine8;
                case 16:
                    return Cosine16;
                case 32:
                    return Cosine32;
                default:
                    throw new ArgumentOutOfRangeException(nameof(size));
            }
        }

        private static int[] CreateCosine(int size)
        {
            int[] matrix = new int[size * size];
            for (int frequency = 0; frequency < size; frequency++)
            {
                for (int position = 0; position < size; position++)
                {
                    matrix[(frequency * size) + position] = Basis(frequency, position, size);
                }
            }

            return matrix;
        }

        private static int Basis(int frequency, int position, int size)
        {
            if (frequency == 0)
            {
                return 64;
            }
            int angle = (((2 * position) + 1) * frequency * (32 / size)) & 127;
            if (angle > 64)
            {
                angle = 128 - angle;
            }
            return angle > 32 ? -CosineMagnitudes[64 - angle] : CosineMagnitudes[angle];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (int Width, int Height) ActiveExtent(ReadOnlySpan<int> coefficients, int size, int minimum, int maximum)
        {
            int activeWidth = 0;
            int activeHeight = 0;
            for (int i = 0; i < (size * size); i++)
            {
                int value = coefficients[i];
                if (value < minimum || value > maximum)
                {
                    throw new ArgumentOutOfRangeException(nameof(coefficients));
                }

                if (value != 0)
                {
                    activeWidth = Math.Max(activeWidth, (i % size) + 1);
                    activeHeight = (i / size) + 1;
                }
            }
            return (activeWidth, activeHeight);
        }
    }
}
