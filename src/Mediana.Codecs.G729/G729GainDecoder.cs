// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal class G729GainDecoder
    {
        private const int InitialEnergy = -14 << 10;
        private readonly int[] history = [InitialEnergy, InitialEnergy, InitialEnergy, InitialEnergy];

        public int PitchGain { get; private set; }
        public int InnovationGain { get; private set; }

        public void Reset()
        {
            history.AsSpan().Fill(InitialEnergy);
            PitchGain = InnovationGain = 0;
        }

        public void Decode(int code, ReadOnlySpan<short> innovation, bool erased)
        {
            int nextEnergy;
            if (erased)
            {
                PitchGain = Math.Min(29491, MultiplyQ15(PitchGain, 29491));
                InnovationGain = MultiplyQ15(InnovationGain, 32111);
                nextEnergy = Math.Max(InitialEnergy, ((history[0] + history[1] + history[2] + history[3]) >> 2) - 4096);
            }
            else
            {
                int first = 2 * G729GainTables.FirstIndex[code >> 4];
                int second = 2 * G729GainTables.SecondIndex[code & 15];
                ReadOnlySpan<short> firstStage = G729GainTables.FirstStage;
                ReadOnlySpan<short> secondStage = G729GainTables.SecondStage;
                PitchGain = Clip16(firstStage[first] + secondStage[second]);

                int correction = firstStage[first + 1] + secondStage[second + 1];
                int predicted = PredictInnovationGain(innovation, out int exponent);
                InnovationGain = ShiftSaturating(DoubledProduct(correction >> 1, predicted), exponent - 10) >> 16;
                Log2(correction, out int whole, out int fraction);
                int log = ((whole - 13) << 16) + (fraction << 1);
                nextEnergy = MultiplyQ15(ShiftSaturating(log, 13) >> 16, 24660);
            }

            history[3] = history[2];
            history[2] = history[1];
            history[1] = history[0];
            history[0] = nextEnergy;
        }

        private int PredictInnovationGain(ReadOnlySpan<short> innovation, out int exponent)
        {
            long squares = 0;
            foreach (short sample in innovation)
            {
                squares += sample * sample;
            }
            Log2(Clip32(squares * 2), out int whole, out int fraction);
            int meanRemovedEnergy = AddProduct(MultiplySplit(whole, fraction, -24660), 32588, 32);
            int prediction = ShiftSaturating(meanRemovedEnergy, 10);
            ReadOnlySpan<short> coefficients = G729GainTables.Prediction;
            for (int i = 0; i < history.Length; i++)
            {
                prediction = AddProduct(prediction, coefficients[i], history[i]);
            }
            int amplitudeLog = DoubledProduct(prediction >> 16, 5439) >> 8;
            exponent = amplitudeLog >> 16;
            return Pow2(14, (amplitudeLog >> 1) & 0x7fff);
        }
    }
}
