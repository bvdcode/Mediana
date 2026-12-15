// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8CoefficientWriter
    {
        private static ReadOnlySpan<byte> Codes => [2, 6, 28, 58, 59, 60, 61, 124, 125, 126, 127, 0];
        private static ReadOnlySpan<byte> Lengths => [2, 3, 5, 6, 6, 6, 6, 7, 7, 7, 7, 1];
        private static ReadOnlySpan<sbyte> Tree => [-11, 2, 0, 4, -1, 6, 8, 12, -2, 10, -3, -4, 14, 16, -5, -6, 18, 20, -7, -8, -9, -10];
        private static ReadOnlySpan<byte> ExtraProbabilities => [159, 165, 145, 173, 148, 140, 176, 155, 140, 135, 180, 157, 141, 134, 130, 254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129];

        internal static bool Write(Vp8BooleanWriter writer, ReadOnlySpan<short> coefficients, int plane, int context)
        {
            int first = plane == 0 ? 1 : 0;
            if (coefficients[first..16].IndexOfAnyExcept((short)0) < 0)
            {
                int band = Vp8ProbabilityTables.Bands[first];
                writer.Write(false, Vp8ProbabilityTables.Coefficients[((plane * 8 + band) * 3 + context) * 11]);
                return false;
            }
            int last = 15;
            while (coefficients[Vp8ProbabilityTables.Zigzag[last]] == 0) { last--; }
            bool precedingZero = false;
            for (int position = first; position < 16; position++)
            {
                ReadOnlySpan<byte> probabilities = Vp8ProbabilityTables.Coefficients.Slice(
                    ((plane * 8 + Vp8ProbabilityTables.Bands[position]) * 3 + context) * 11, 11);
                if (!precedingZero)
                {
                    writer.Write(position <= last, probabilities[0]);
                    if (position > last)
                    {
                        break;
                    }
                }
                int value = coefficients[Vp8ProbabilityTables.Zigzag[position]];
                precedingZero = value == 0;
                writer.Write(!precedingZero, probabilities[1]);
                if (precedingZero)
                {
                    context = 0;
                    continue;
                }
                int magnitude = Math.Abs(value);
                writer.Write(magnitude > 1, probabilities[2]);
                if (magnitude == 1)
                {
                    writer.Write(value < 0);
                    context = 1;
                    continue;
                }
                int category = magnitude switch
                {
                    <= 4 => magnitude,
                    <= 6 => 5,
                    <= 10 => 6,
                    <= 18 => 7,
                    <= 34 => 8,
                    <= 66 => 9,
                    <= 2114 => 10,
                    _ => throw new InvalidOperationException("VP8 coefficient exceeds its token range.")
                };
                WriteToken(writer, category, probabilities);
                if (category >= 5)
                {
                    int extraCount = category == 10 ? 11 : category - 4;
                    int minimum = category == 10 ? 67 : (1 << extraCount) + 3;
                    int extra = magnitude - minimum;
                    int start = category == 10 ? 15 : (extraCount * (extraCount - 1)) / 2;
                    for (int index = 0; index < extraCount; index++)
                    {
                        writer.Write(((extra >> (extraCount - 1 - index)) & 1) != 0, ExtraProbabilities[start + index]);
                    }
                }
                writer.Write(value < 0);
                context = 2;
            }
            return true;
        }

        private static void WriteToken(Vp8BooleanWriter writer, int token, ReadOnlySpan<byte> probabilities)
        {
            int node = 6;
            int bits = Lengths[token] - 3;
            for (int bit = bits - 1; bit >= 0; bit--)
            {
                bool value = ((Codes[token] >> bit) & 1) != 0;
                writer.Write(value, probabilities[node / 2]);
                node = Tree[node + (value ? 1 : 0)];
            }
        }
    }
}
