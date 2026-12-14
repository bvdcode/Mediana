// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal class G729PostFilter
    {
        private const int Subframe = G729Excitation.SubframeSamples;
        private const int HistoryLength = G729Excitation.MaximumPitch;
        private const int LpcOrder = G729SpectralDecoder.Order;
        private const int ImpulseLength = 22;

        private readonly short[] residual = new short[HistoryLength + Subframe];
        private readonly short[] normalizedResidual = new short[HistoryLength + Subframe];
        private readonly short[] synthesis = new short[LpcOrder + Subframe];
        private int tiltMemory;
        private int previousGain = 4096;
        private int input1;
        private int input2;
        private int output1;
        private int output2;

        public void Apply(ReadOnlySpan<short> signal, ReadOnlySpan<short> coefficients, int pitch, Span<short> output)
        {
            Span<short> numerator = stackalloc short[LpcOrder + 1];
            Span<short> denominator = stackalloc short[LpcOrder + 1];
            G729LinearPrediction.Expand(coefficients, 18022, numerator);
            G729LinearPrediction.Expand(coefficients, 22938, denominator);
            Span<short> currentResidual = residual.AsSpan(HistoryLength);
            G729LinearPrediction.Residual(numerator, signal, currentResidual);
            int absoluteSum = 0;
            for (int i = 0; i < Subframe; i++)
            {
                int scaled = currentResidual[i] >> 2;
                normalizedResidual[HistoryLength + i] = (short)scaled;
                absoluteSum += Math.Abs(scaled);
            }

            ApplyHarmonicFilter(pitch, absoluteSum, output);
            ApplyTiltFilter(numerator, denominator, output);
            G729LinearPrediction.Synthesize(denominator, output, synthesis);
            Span<short> filtered = synthesis.AsSpan(LpcOrder);
            filtered[^LpcOrder..].CopyTo(synthesis);
            AdjustGain(signal[LpcOrder..], filtered);
            HighPass(filtered, output);

            residual.AsSpan(Subframe).CopyTo(residual);
            normalizedResidual.AsSpan(Subframe).CopyTo(normalizedResidual);
        }

        public void Reset()
        {
            residual.AsSpan().Clear();
            normalizedResidual.AsSpan().Clear();
            synthesis.AsSpan().Clear();
            tiltMemory = input1 = input2 = output1 = output2 = 0;
            previousGain = 4096;
        }

        private void ApplyHarmonicFilter(int pitch, int absoluteSum, Span<short> output)
        {
            int firstLag = Math.Min(pitch, HistoryLength - 3) - 3;
            ReadOnlySpan<short> current = normalizedResidual.AsSpan(HistoryLength);
            int maximum = int.MinValue;
            int lag = firstLag;
            const int MaxDelayedMagnitude = 8192;
            bool bounded = absoluteSum <= int.MaxValue / (2 * MaxDelayedMagnitude);
            for (int candidate = firstLag; candidate <= firstLag + 6; candidate++)
            {
                ReadOnlySpan<short> lagged = normalizedResidual.AsSpan(HistoryLength - candidate, Subframe);
                int correlation = bounded ? 2 * G729Correlation.Dot(current, lagged) : G729Correlation.DotSaturating(current, lagged);
                if (correlation > maximum)
                {
                    maximum = correlation;
                    lag = candidate;
                }
            }
            ReadOnlySpan<short> candidateSamples = normalizedResidual.AsSpan(HistoryLength - lag, Subframe);
            int delayedEnergy = G729Correlation.Energy(candidateSamples, 1);
            int currentEnergy = G729Correlation.Energy(current, 1);
            maximum = Math.Max(0, maximum);
            int shift = NormalizePositive(Math.Max(maximum, Math.Max(delayedEnergy, currentEnergy)));
            int peak = RoundToHighWord(maximum << shift);
            int delayed = RoundToHighWord(delayedEnergy << shift);
            int energy = RoundToHighWord(currentEnergy << shift);
            ReadOnlySpan<short> unscaled = residual.AsSpan(HistoryLength);
            if (2 * peak * (long)peak < delayed * energy)
            {
                unscaled.CopyTo(output);
                return;
            }

            int delayedWeight = 10923;
            int currentWeight = 21845;
            if (peak <= delayed)
            {
                int halfPeak = peak >> 2;
                int sum = halfPeak + (delayed >> 1);
                delayedWeight = sum > 0 ? RatioQ15(halfPeak, sum) : 0;
                currentWeight = short.MaxValue - delayedWeight;
            }
            ReadOnlySpan<short> delayedSignal = residual.AsSpan(HistoryLength - lag, Subframe);
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = Clip16(MultiplyQ15(currentWeight, unscaled[i]) + MultiplyQ15(delayedWeight, delayedSignal[i]));
            }
        }

        private void ApplyTiltFilter(ReadOnlySpan<short> numerator, ReadOnlySpan<short> denominator, Span<short> signal)
        {
            Span<short> impulse = stackalloc short[ImpulseLength];
            impulse.Clear();
            numerator.CopyTo(impulse);
            Span<short> response = stackalloc short[LpcOrder + ImpulseLength];
            response[..LpcOrder].Clear();
            G729LinearPrediction.Synthesize(denominator, impulse, response);
            ReadOnlySpan<short> h = response[LpcOrder..];
            int correlation = G729Correlation.DotSaturating(h[..^1], h[1..]) >> 16;
            int energy = G729Correlation.Energy(h) >> 16;
            int coefficient = correlation > 0 ? RatioQ15(MultiplyQ15(correlation, 26214), energy) : 0;
            int previous = tiltMemory;
            for (int i = 0; i < signal.Length; i++)
            {
                int current = signal[i];
                signal[i] = Clip16(current - MultiplyQ15(coefficient, previous));
                previous = current;
            }
            tiltMemory = previous;
        }

        private void AdjustGain(ReadOnlySpan<short> source, Span<short> filtered)
        {
            int filteredEnergy = ScaledEnergy(filtered);
            if (filteredEnergy == 0)
            {
                previousGain = 0;
                return;
            }
            int sourceEnergy = ScaledEnergy(source);
            int step = 0;
            if (sourceEnergy != 0)
            {
                int outShift = NormalizePositive(filteredEnergy) - 1;
                int inShift = NormalizePositive(sourceEnergy);
                int outputMantissa = RoundToHighWord(ShiftSaturating(filteredEnergy, outShift));
                int inputMantissa = RoundToHighWord(sourceEnergy << inShift);
                int ratio = ShiftSaturating(RatioQ15(outputMantissa, inputMantissa) << 7, inShift - outShift);
                step = MultiplyQ15(RoundToHighWord(ShiftSaturating(InverseSquareRoot(ratio), 9)), 3276);
            }

            int gain = previousGain;
            for (int i = 0; i < filtered.Length; i++)
            {
                gain = Clip16(MultiplyQ15(gain, 29491) + step);
                filtered[i] = (short)(ShiftSaturating(DoubledProduct(filtered[i], gain), 3) >> 16);
            }
            previousGain = gain;
        }

        private void HighPass(ReadOnlySpan<short> input, Span<short> output)
        {
            for (int i = 0; i < input.Length; i++)
            {
                int current = input[i];
                int sum = Clip32((long)MultiplySplit(output1, 15836) + MultiplySplit(output2, -7667));
                sum = AddProduct(sum, current, 7699);
                sum = AddProduct(sum, input1, -15398);
                sum = AddProduct(sum, input2, 7699);
                int filtered = ShiftSaturating(sum, 2);
                output[i] = RoundToHighWord(ShiftSaturating(filtered, 1));
                input2 = input1;
                input1 = current;
                output2 = output1;
                output1 = filtered;
            }
        }

        private static int ScaledEnergy(ReadOnlySpan<short> signal)
        {
            long sum = 0;
            foreach (short sample in signal)
            {
                int scaled = sample >> 2;
                sum += scaled * scaled;
            }
            return Clip32(sum * 2);
        }
    }
}
