// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal static class G729LinearPrediction
    {
        private const int Order = G729SpectralDecoder.Order;

        public static bool Synthesize(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> excitation, Span<short> signal)
        {
            bool clipped = false;
            for (int i = 0; i < excitation.Length; i++)
            {
                int current = i + Order;
                int sum = DoubledProduct(excitation[i], coefficients[0]);
                for (int tap = 1; tap <= Order; tap++)
                {
                    long next = (long)sum - DoubledProduct(coefficients[tap], signal[current - tap]);
                    sum = Clip32(next);
                    clipped |= next != sum;
                }

                long scaled = (long)sum << 3;
                int clippedScaled = Clip32(scaled);
                clipped |= scaled != clippedScaled || clippedScaled > int.MaxValue - 32768;
                signal[current] = RoundToHighWord(clippedScaled);
            }
            return clipped;
        }

        public static void Residual(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> signal, Span<short> residual)
        {
            for (int i = 0; i < residual.Length; i++)
            {
                int current = i + Order;
                int sum = DoubledProduct(signal[current], coefficients[0]);
                for (int tap = 1; tap <= Order; tap++)
                {
                    sum = AddProduct(sum, signal[current - tap], coefficients[tap]);
                }
                residual[i] = RoundToHighWord(ShiftSaturating(sum, 3));
            }
        }

        public static void Expand(ReadOnlySpan<short> coefficients, int bandwidth, Span<short> weighted)
        {
            weighted[0] = coefficients[0];
            int power = bandwidth;
            for (int i = 1; i < coefficients.Length; i++)
            {
                weighted[i] = RoundToHighWord(DoubledProduct(coefficients[i], power));
                power = RoundToHighWord(DoubledProduct(power, bandwidth));
            }
        }
    }
}
