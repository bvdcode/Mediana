// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal class G729GainState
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
                int predicted = PredictInnovationGain(innovation, out int exponent);
                ReadCodeword(code, out int pitch, out int correction);
                PitchGain = pitch;
                InnovationGain = ScaleInnovationGain(correction, predicted, exponent);
                nextEnergy = CorrectionEnergy(correction);
            }
            RecordEnergy(nextEnergy);
        }

        public int Quantize(ReadOnlySpan<short> innovation, ReadOnlySpan<float> target, ReadOnlySpan<float> adaptive,
            ReadOnlySpan<float> fixedResponse, bool tame)
        {
            int predicted = PredictInnovationGain(innovation, out int exponent);
            float adaptiveEnergy = G729EncoderFilters.Dot(adaptive, adaptive);
            float fixedEnergy = G729EncoderFilters.Dot(fixedResponse, fixedResponse);
            float adaptiveTarget = -2f * G729EncoderFilters.Dot(target, adaptive);
            float fixedTarget = -2f * G729EncoderFilters.Dot(target, fixedResponse);
            float cross = 2f * G729EncoderFilters.Dot(adaptive, fixedResponse);
            float lowest = float.PositiveInfinity;
            int best = 0;
            int savedCorrection = 0;
            for (int code = 0; code < 128; code++)
            {
                ReadCodeword(code, out int pitch, out int correction);
                float pitchGain = pitch / 16384f;
                if (tame && pitchGain > G729PitchTaming.MaximumTamedGain)
                {
                    continue;
                }
                int quantizedInnovation = ScaleInnovationGain(correction, predicted, exponent);
                float fixedGain = quantizedInnovation * 0.5f;
                float error = pitchGain * (pitchGain * adaptiveEnergy + adaptiveTarget + fixedGain * cross) +
                    fixedGain * (fixedGain * fixedEnergy + fixedTarget);
                if (error < lowest)
                {
                    lowest = error;
                    best = code;
                    PitchGain = pitch;
                    InnovationGain = quantizedInnovation;
                    savedCorrection = correction;
                }
            }
            RecordEnergy(CorrectionEnergy(savedCorrection));
            return best;
        }

        private static void ReadCodeword(int code, out int pitch, out int correction)
        {
            int first = 2 * G729GainTables.FirstIndex[code >> 4];
            int second = 2 * G729GainTables.SecondIndex[code & 15];
            ReadOnlySpan<short> firstStage = G729GainTables.FirstStage;
            ReadOnlySpan<short> secondStage = G729GainTables.SecondStage;
            pitch = Clip16(firstStage[first] + secondStage[second]);
            correction = firstStage[first + 1] + secondStage[second + 1];
        }

        private static int ScaleInnovationGain(int correction, int predicted, int exponent) =>
            ShiftSaturating(DoubledProduct(correction >> 1, predicted), exponent - 10) >> 16;

        private static int CorrectionEnergy(int correction)
        {
            Log2(correction, out int whole, out int fraction);
            int log = ((whole - 13) << 16) + (fraction << 1);
            return MultiplyQ15(ShiftSaturating(log, 13) >> 16, 24660);
        }

        private void RecordEnergy(int nextEnergy)
        {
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
