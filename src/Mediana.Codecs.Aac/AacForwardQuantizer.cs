// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Aac
{
    internal static class AacForwardQuantizer
    {
        private static readonly double[] Midpoints = CreateMidpoints();
        private static readonly double[] ForwardGains = AacQuantizer.CreateGains(-3.0 / 16);

        public static int CoarsestNonzeroScale(double maximum)
        {
            if (maximum == 0)
            {
                return -1;
            }
            int lower = 0;
            int upper = AacQuantizer.MaximumScale;
            while (lower <= upper)
            {
                int middle = (lower + upper) / 2;
                if (maximum > AacQuantizer.Gain(middle) * 0.5)
                {
                    lower = middle + 1;
                }
                else
                {
                    upper = middle - 1;
                }
            }
            return upper;
        }

        public static double Quantize(ReadOnlySpan<double> spectrum, ReadOnlySpan<double> powered, Span<int> output, int scale)
        {
            double forward = ForwardGains[scale];
            double inverse = AacQuantizer.Gain(scale);
            int bin = 0;
            double error = 0;
            if (Vector128.IsHardwareAccelerated && powered.Length >= spectrum.Length && output.Length >= spectrum.Length)
            {
                bin = QuantizePairs(spectrum, powered, output, forward, inverse, ref error);
            }
            for (; bin < spectrum.Length; bin++)
            {
                double value = Math.Abs(spectrum[bin]);
                double position = powered[bin] * forward;
                if (position >= AacQuantizer.MaximumMagnitude + 1)
                {
                    return double.PositiveInfinity;
                }
                int magnitude = (int)position;
                if (value > Midpoints[magnitude] * inverse)
                {
                    magnitude++;
                }
                output[bin] = spectrum[bin] < 0 ? -magnitude : magnitude;
                double difference = value - AacQuantizer.PowerFourThirds(magnitude) * inverse;
                error += difference * difference;
            }
            return error;
        }

        private static int QuantizePairs(ReadOnlySpan<double> spectrum, ReadOnlySpan<double> powered,
            Span<int> output, double forward, double inverse, ref double error)
        {
            int bin = 0;
            Vector128<double> powerFactor = Vector128.Create(forward);
            Vector128<double> inverseFactor = Vector128.Create(inverse);
            Vector128<double> limit = Vector128.Create((double)(AacQuantizer.MaximumMagnitude + 1));
            Vector128<double> zero = Vector128<double>.Zero;
            ref double coefficients = ref MemoryMarshal.GetReference(spectrum);
            ref double powers = ref MemoryMarshal.GetReference(powered);
            for (; bin <= spectrum.Length - Vector128<double>.Count; bin += Vector128<double>.Count)
            {
                Vector128<double> positions = Vector128.LoadUnsafe(ref powers, (nuint)bin) * powerFactor;
                if (!Vector128.GreaterThanOrEqualAll(positions, zero) || !Vector128.LessThanAll(positions, limit))
                {
                    break;
                }
                int first = (int)positions.GetElement(0);
                int second = (int)positions.GetElement(1);
                Vector128<double> samples = Vector128.LoadUnsafe(ref coefficients, (nuint)bin);
                Vector128<double> values = Vector128.Abs(samples);
                Vector128<double> thresholds = Vector128.Create(Midpoints[first], Midpoints[second]) * inverseFactor;
                uint roundingMask = Vector128.GreaterThan(values, thresholds).ExtractMostSignificantBits();
                first += (int)(roundingMask & 1);
                second += (int)(roundingMask >> 1);
                output[bin] = samples.GetElement(0) < 0 ? -first : first;
                output[bin + 1] = samples.GetElement(1) < 0 ? -second : second;

                Vector128<double> reconstructed = Vector128.Create(AacQuantizer.PowerFourThirds(first), AacQuantizer.PowerFourThirds(second)) * inverseFactor;
                Vector128<double> difference = values - reconstructed;
                Vector128<double> squared = difference * difference;
                error += squared.GetElement(0);
                error += squared.GetElement(1);
            }
            return bin;
        }

        private static double[] CreateMidpoints()
        {
            double[] values = new double[AacQuantizer.MaximumMagnitude + 1];
            for (int index = 0; index < AacQuantizer.MaximumMagnitude; index++)
            {
                values[index] = (AacQuantizer.PowerFourThirds(index) + AacQuantizer.PowerFourThirds(index + 1)) * 0.5;
            }
            values[AacQuantizer.MaximumMagnitude] = double.PositiveInfinity;
            return values;
        }
    }
}
