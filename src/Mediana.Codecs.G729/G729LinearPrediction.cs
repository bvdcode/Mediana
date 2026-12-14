// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal static class G729LinearPrediction
    {
        private const int Order = G729SpectralDecoder.Order;

        public static bool Synthesize(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> excitation, Span<short> signal)
        {
            if (Sse2.IsSupported && HasBoundedSum(coefficients))
            {
                return SynthesizeBoundedSse2(coefficients, excitation, signal);
            }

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

        private static bool HasBoundedSum(ReadOnlySpan<short> coefficients)
        {
            int absoluteSum = 0;
            foreach (short coefficient in coefficients)
            {
                absoluteSum += Math.Abs((int)coefficient);
            }
            return absoluteSum <= short.MaxValue;
        }

        private static bool SynthesizeBoundedSse2(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> excitation, Span<short> signal)
        {
            Vector128<short> taps = Vector128.Create(coefficients[10], coefficients[9], coefficients[8], coefficients[7],
                coefficients[6], coefficients[5], coefficients[4], coefficients[3]);
            int leading = coefficients[0];
            int previous = coefficients[1];
            int previous2 = coefficients[2];
            ref short signalStart = ref MemoryMarshal.GetReference(signal);
            bool clipped = false;
            for (int i = 0; i < excitation.Length; i++)
            {
                Vector128<short> history = Vector128.LoadUnsafe(ref signalStart, (nuint)i);
                int prediction = Vector128.Sum(Sse2.MultiplyAddAdjacent(taps, history));
                prediction += signal[i + 9] * previous + signal[i + 8] * previous2;
                int linear = excitation[i] * leading - prediction;
                clipped |= linear is < -(1 << 27) or >= (1 << 27) - (1 << 11);
                signal[i + Order] = Clip16((linear + 2048) >> 12);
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
