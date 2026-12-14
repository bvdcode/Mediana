// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G722
{
    internal class G722Predictor(bool highBand)
    {
        private const int Order = 6;
        private readonly int[] zeroCoefficients = new int[Order];
        private readonly int[] differences = new int[Order];
        private readonly int scaleOffset = highBand ? 10 : 8;
        private readonly int logLimit = (highBand ? 11 : 9) << 11;
        private int pole1;
        private int pole2;
        private int partialSign1;
        private int partialSign2;
        private int previousReconstruction;
        private int zeroPrediction;
        private int logScale;

        public int Prediction { get; private set; }
        public int Scale { get; private set; } = highBand ? 2 : 8;

        public int Reconstruct(int quantized) => Math.Clamp(Prediction + InverseQuantize(quantized), -16384, 16383);

        public void AdvanceLow(int code) => Advance(G722Quantization.Low4[code], G722Quantization.LowLogSteps[code]);

        public void AdvanceHigh(int code) => Advance(G722Quantization.High2[code], (code & 1) == 0 ? 798 : -214);

        public void Reset()
        {
            zeroCoefficients.AsSpan().Clear();
            differences.AsSpan().Clear();
            pole1 = pole2 = partialSign1 = partialSign2 = previousReconstruction = zeroPrediction = logScale = Prediction = 0;
            Scale = highBand ? 2 : 8;
        }

        private int InverseQuantize(int factor) => Scale * factor >> 10;

        private void Advance(int inverseQuantizer, int logStep)
        {
            int difference = InverseQuantize(inverseQuantizer);
            int reconstructed = Math.Clamp((Prediction + difference) * 2, short.MinValue, short.MaxValue);
            int partialSign = (zeroPrediction + difference) >> 31;
            UpdatePoles(partialSign);
            int polePrediction = (pole1 * reconstructed >> 15) + (pole2 * previousReconstruction >> 15);
            previousReconstruction = reconstructed;
            UpdateZeros(difference);
            Prediction = Math.Clamp(polePrediction + zeroPrediction, short.MinValue, short.MaxValue);

            logScale = Math.Clamp((logScale * 127 >> 7) + logStep, 0, logLimit);
            int mantissa = G722Quantization.LogToLinear[(logScale >> 6) & 31];
            Scale = (mantissa << (logScale >> 11)) >> scaleOffset;
        }

        private void UpdatePoles(int sign)
        {
            bool sameSign = sign == partialSign1;
            int coupling = Math.Clamp(pole1 * 4, short.MinValue, short.MaxValue);
            if (sameSign)
            {
                coupling = Math.Min(-coupling, short.MaxValue);
            }
            int secondCorrection = sign == partialSign2 ? 128 : -128;
            pole2 = Math.Clamp((pole2 * 127 >> 7) + (coupling >> 7) + secondCorrection, -12288, 12288);
            int firstLimit = 15360 - pole2;
            pole1 = Math.Clamp((pole1 * 255 >> 8) + (sameSign ? 192 : -192), -firstLimit, firstLimit);
            partialSign2 = partialSign1;
            partialSign1 = sign;
        }

        private void UpdateZeros(int difference)
        {
            int correction = difference == 0 ? 0 : 128;
            int prediction = 0;
            for (int tap = Order - 1; tap >= 0; tap--)
            {
                int coefficient = (zeroCoefficients[tap] * 255 >> 8) +
                    ((differences[tap] ^ difference) < 0 ? -correction : correction);
                int delayed = tap == 0 ? difference : differences[tap - 1];
                zeroCoefficients[tap] = coefficient;
                differences[tap] = delayed;
                prediction += coefficient * delayed >> 14;
            }
            zeroPrediction = prediction;
        }
    }
}
