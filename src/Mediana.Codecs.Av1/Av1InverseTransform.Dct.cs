// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal static partial class Av1InverseTransform
    {
        private static ReadOnlySpan<byte> BitReversal8 => [0, 4, 2, 6, 1, 5, 3, 7];
        private static ReadOnlySpan<byte> BitReversal16 => [0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15];
        private static ReadOnlySpan<byte> BitReversal32 =>
            [0, 16, 8, 24, 4, 20, 12, 28, 2, 18, 10, 26, 6, 22, 14, 30,
             1, 17, 9, 25, 5, 21, 13, 29, 3, 19, 11, 27, 7, 23, 15, 31];
        private static ReadOnlySpan<byte> BitReversal64 =>
            [0, 32, 16, 48, 8, 40, 24, 56, 4, 36, 20, 52, 12, 44, 28, 60,
             2, 34, 18, 50, 10, 42, 26, 58, 6, 38, 22, 54, 14, 46, 30, 62,
             1, 33, 17, 49, 9, 41, 25, 57, 5, 37, 21, 53, 13, 45, 29, 61,
             3, 35, 19, 51, 11, 43, 27, 59, 7, 39, 23, 55, 15, 47, 31, 63];

        private static void Dct<T, TKernel>(Span<T> values, TKernel kernel)
            where T : unmanaged where TKernel : struct, IInverseDctKernel<T>
        {
            if (values.Length == 4)
            {
                kernel.Transform4(values);
                return;
            }
            int n = BitOperations.Log2((uint)values.Length);
            ApplyBitReversalPermutation(values, BitReversalPermutation(values.Length));
            if (n == 6)
            {
                for (int i = 0; i < 16; i++) { kernel.Rotate(values, 32 + i, 63 - i, 63 - 4 * Reverse(4, i), false); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 8; i++) { kernel.Rotate(values, 16 + i, 31 - i, 6 + (Reverse(3, 7 - i) << 3), false); }
            }
            if (n == 6)
            {
                for (int i = 0; i < 16; i++) { kernel.Hadamard(values, 32 + i * 2, 33 + i * 2, (i & 1) != 0); }
            }
            if (n >= 4)
            {
                for (int i = 0; i < 4; i++) { kernel.Rotate(values, 8 + i, 15 - i, 12 + (Reverse(2, 3 - i) << 4), false); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 8; i++) { kernel.Hadamard(values, 16 + 2 * i, 17 + 2 * i, (i & 1) != 0); }
            }
            if (n == 6)
            {
                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 2; j++) { kernel.Rotate(values, 62 - i * 4 - j, 33 + i * 4 + j, 60 - 16 * Reverse(2, i) + 64 * j, true); }
                }
            }
            if (n >= 3)
            {
                for (int i = 0; i < 2; i++) { kernel.Rotate(values, 4 + i, 7 - i, 56 - 32 * i, false); }
            }
            if (n >= 4)
            {
                for (int i = 0; i < 4; i++) { kernel.Hadamard(values, 8 + 2 * i, 9 + 2 * i, (i & 1) != 0); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 2; j++) { kernel.Rotate(values, 30 - 4 * i - j, 17 + 4 * i + j, 24 + (j << 6) + ((1 - i) << 5), true); }
                }
            }
            if (n == 6)
            {
                for (int i = 0; i < 8; i++)
                {
                    for (int j = 0; j < 2; j++) { kernel.Hadamard(values, 32 + i * 4 + j, 35 + i * 4 - j, (i & 1) != 0); }
                }
            }
            for (int i = 0; i < 2; i++) { kernel.Rotate(values, 2 * i, 2 * i + 1, 32 + 16 * i, i == 0); }
            if (n >= 3)
            {
                for (int i = 0; i < 2; i++) { kernel.Hadamard(values, 4 + 2 * i, 5 + 2 * i, i != 0); }
            }
            if (n >= 4)
            {
                for (int i = 0; i < 2; i++) { kernel.Rotate(values, 14 - i, 9 + i, 48 + 64 * i, true); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 2; j++) { kernel.Hadamard(values, 16 + 4 * i + j, 19 + 4 * i - j, (i & 1) != 0); }
                }
            }
            if (n == 6)
            {
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 4; j++) { kernel.Rotate(values, 61 - i * 8 - j, 34 + i * 8 + j, 56 - i * 32 + (j >> 1) * 64, true); }
                }
            }
            for (int i = 0; i < 2; i++) { kernel.Hadamard(values, i, 3 - i, false); }
            if (n >= 3) { kernel.Rotate(values, 6, 5, 32, true); }
            if (n >= 4)
            {
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 2; j++) { kernel.Hadamard(values, 8 + 4 * i + j, 11 + 4 * i - j, i != 0); }
                }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 4; i++) { kernel.Rotate(values, 29 - i, 18 + i, 48 + (i >> 1) * 64, true); }
            }
            if (n == 6)
            {
                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 4; j++) { kernel.Hadamard(values, 32 + 8 * i + j, 39 + 8 * i - j, (i & 1) != 0); }
                }
            }
            if (n >= 3)
            {
                for (int i = 0; i < 4; i++) { kernel.Hadamard(values, i, 7 - i, false); }
            }
            if (n >= 4)
            {
                for (int i = 0; i < 2; i++) { kernel.Rotate(values, 13 - i, 10 + i, 32, true); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 2; i++)
                {
                    for (int j = 0; j < 4; j++) { kernel.Hadamard(values, 16 + i * 8 + j, 23 + i * 8 - j, i != 0); }
                }
            }
            if (n == 6)
            {
                for (int i = 0; i < 8; i++) { kernel.Rotate(values, 59 - i, 36 + i, i < 4 ? 48 : 112, true); }
            }
            if (n >= 4)
            {
                for (int i = 0; i < 8; i++) { kernel.Hadamard(values, i, 15 - i, false); }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 4; i++) { kernel.Rotate(values, 27 - i, 20 + i, 32, true); }
            }
            if (n == 6)
            {
                for (int i = 0; i < 8; i++)
                {
                    kernel.Hadamard(values, 32 + i, 47 - i, false);
                    kernel.Hadamard(values, 48 + i, 63 - i, true);
                }
            }
            if (n >= 5)
            {
                for (int i = 0; i < 16; i++) { kernel.Hadamard(values, i, 31 - i, false); }
            }
            if (n == 6)
            {
                for (int i = 0; i < 8; i++) { kernel.Rotate(values, 55 - i, 40 + i, 32, true); }
                for (int i = 0; i < 32; i++) { kernel.Hadamard(values, i, 63 - i, false); }
            }
        }
        private static ReadOnlySpan<byte> BitReversalPermutation(int length) => length switch
        {
            8 => BitReversal8,
            16 => BitReversal16,
            32 => BitReversal32,
            64 => BitReversal64,
            _ => throw new ArgumentOutOfRangeException(nameof(length))
        };

        private static void ApplyBitReversalPermutation<T>(Span<T> values, ReadOnlySpan<byte> permutation) where T : unmanaged
        {
            for (int index = 0; index < values.Length; index++)
            {
                int target = permutation[index];
                if (target > index)
                {
                    (values[index], values[target]) = (values[target], values[index]);
                }
            }
        }

        private static void Dct4(Span<int> values, int maximum)
        {
            int first = Round((long)(values[0] + values[2]) * CosPiOverFour);
            int second = Round((long)(values[0] - values[2]) * CosPiOverFour);
            int third = Round((long)values[1] * 1567 - (long)values[3] * 3784);
            int fourth = Round((long)values[1] * 3784 + (long)values[3] * 1567);
            Validate(first, maximum); Validate(second, maximum); Validate(third, maximum); Validate(fourth, maximum);
            values[0] = Clip(first + fourth, maximum);
            values[1] = Clip(second + third, maximum);
            values[2] = Clip(second - third, maximum);
            values[3] = Clip(first - fourth, maximum);
        }
    }
}
