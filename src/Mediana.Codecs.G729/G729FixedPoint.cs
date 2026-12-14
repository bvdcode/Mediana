// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.G729
{
    internal static class G729FixedPoint
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static short Clip16(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Clip32(long value) => (int)Math.Clamp(value, int.MinValue, int.MaxValue);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int DoubledProduct(int left, int right) => Clip32(2L * left * right);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int AddProduct(int sum, int left, int right) => Clip32((long)sum + DoubledProduct(left, right));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SubtractProduct(int sum, int left, int right) => Clip32((long)sum - DoubledProduct(left, right));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int MultiplyQ15(int left, int right) => Clip16(left * right >> 15);

        public static int MultiplySplit(int upper, int lower, int right) =>
            AddProduct(DoubledProduct(upper, right), MultiplyQ15(lower, right), 1);

        public static int MultiplySplit(int left, int right) =>
            MultiplySplit(left >> 16, (left >> 1) & 0x7fff, right);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static short RoundToHighWord(int value) =>
            (short)Math.Min(short.MaxValue, (value >> 16) + ((value >> 15) & 1));

        public static int ShiftSaturating(int value, int bits)
        {
            if (bits < 0)
            {
                return value >> Math.Min(-bits, 31);
            }
            return Clip32((long)value << Math.Min(bits, 31));
        }

        public static int RoundShiftRight(int value, int bits) =>
            bits is > 0 and <= 31 ? (value >> bits) + ((value >> (bits - 1)) & 1) : bits > 31 ? 0 : ShiftSaturating(value, -bits);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int NormalizePositive(int value) => BitOperations.LeadingZeroCount((uint)value) - 1;

        public static int RatioQ15(int numerator, int denominator) =>
            numerator == denominator ? short.MaxValue : (numerator << 15) / denominator;

        public static void Log2(int value, out int exponent, out int fraction)
        {
            if (value <= 0)
            {
                exponent = fraction = 0;
                return;
            }
            int shift = NormalizePositive(value);
            int scaled = value << shift;
            exponent = 30 - shift;
            fraction = Interpolate(G729MathTables.Log, (scaled >> 25) - 32, (scaled >> 10) & 0x7fff) >> 16;
        }

        public static int Pow2(int exponent, int fraction) =>
            RoundShiftRight(Interpolate(G729MathTables.Power, fraction >> 10, (fraction << 5) & 0x7fff), 30 - exponent);

        public static int InverseSquareRoot(int value)
        {
            if (value <= 0)
            {
                return 0x3fffffff;
            }
            int shift = NormalizePositive(value);
            int scaled = value << shift;
            int exponent = 30 - shift;
            scaled >>= 1 - (exponent & 1);
            return Interpolate(G729MathTables.InverseSquareRoot, (scaled >> 25) - 16, (scaled >> 10) & 0x7fff) >> ((exponent >> 1) + 1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Interpolate(ReadOnlySpan<short> table, int index, int fraction) =>
            (table[index] << 16) + 2 * (table[index + 1] - table[index]) * fraction;
    }
}
