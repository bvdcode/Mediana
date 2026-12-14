// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal class G729Excitation
    {
        public const int SubframeSamples = 40;
        public const int MaximumPitch = 143;
        private const int MinimumPitch = 20;
        private const int InterpolationTaps = 10;
        private const int HistorySamples = MaximumPitch + InterpolationTaps + 1;

        private static ReadOnlySpan<short> FractionalPitchWeights =>
        [
            29443, 25207, 14701, 3143, -4402, -5850, -2783, 1211, 3130, 2259, 0, -1652,
            -1666, -464, 756, 1099, 550, -245, -634, -451, 0, 308, 296, 78, -120,
            -165, -79, 34, 91, 70, 0
        ];

        private readonly short[] history = new short[HistorySamples + 2 * SubframeSamples];
        private readonly G729GainDecoder gain = new();
        private int previousLag = 60;
        private int firstLag;
        private int sharpening = 3277;
        private ushort random = 21845;

        public int WriteSubframe(G729Subframe parameters, bool first, bool erased, bool badParity, Span<short> synthesis,
            ReadOnlySpan<short> coefficients)
        {
            int pitch = ReadPitch(parameters.Pitch, first, erased || badParity, out int fraction);
            if (first)
            {
                firstLag = pitch;
            }
            int offset = HistorySamples + (first ? 0 : SubframeSamples);
            Span<short> excitation = history.AsSpan(offset, SubframeSamples);
            PredictPastExcitation(offset, pitch, fraction);
            Span<short> innovation = stackalloc short[SubframeSamples];
            int fixedIndex = erased ? NextRandom() & 8191 : parameters.FixedIndex;
            int signs = erased ? NextRandom() & 15 : parameters.PulseSigns;
            WriteInnovation(fixedIndex, signs, pitch, innovation);
            gain.Decode(parameters.GainIndex, innovation, erased);
            sharpening = Math.Clamp(gain.PitchGain, 3277, 13017);
            for (int i = 0; i < excitation.Length; i++)
            {
                int scaled = AddProduct(DoubledProduct(excitation[i], gain.PitchGain), innovation[i], gain.InnovationGain);
                excitation[i] = RoundToHighWord(ShiftSaturating(scaled, 1));
            }

            if (G729LinearPrediction.Synthesize(coefficients, excitation, synthesis))
            {
                for (int i = 0; i < history.Length; i++)
                {
                    history[i] >>= 2;
                }
                G729LinearPrediction.Synthesize(coefficients, excitation, synthesis);
            }
            return pitch;
        }

        public void Advance() => history.AsSpan(2 * SubframeSamples).CopyTo(history);

        public void Reset()
        {
            gain.Reset();
            history.AsSpan().Clear();
            previousLag = 60;
            sharpening = 3277;
            random = 21845;
        }

        private int ReadPitch(int encoded, bool first, bool lost, out int fraction)
        {
            int lag;
            if (lost)
            {
                lag = previousLag;
                fraction = 0;
                previousLag = Math.Min(previousLag + 1, MaximumPitch);
                return lag;
            }

            if (first)
            {
                lag = encoded < 197 ? (encoded + 2) / 3 + 19 : encoded - 112;
                fraction = encoded < 197 ? encoded - 3 * lag + 58 : 0;
            }
            else
            {
                int minimum = Math.Clamp(firstLag - 5, MinimumPitch, MaximumPitch - 9);
                int relative = (encoded + 2) / 3 - 1;
                lag = minimum + relative;
                fraction = encoded - 2 - 3 * relative;
            }
            previousLag = lag;
            return lag;
        }

        private void PredictPastExcitation(int offset, int pitch, int fraction)
        {
            int phase = -fraction;
            int sample = offset - pitch;
            if (phase < 0)
            {
                phase += 3;
                sample--;
            }

            ReadOnlySpan<short> weights = FractionalPitchWeights;
            for (int i = 0; i < SubframeSamples; i++)
            {
                int center = sample + i;
                int sum = 0;
                for (int tap = 0; tap < InterpolationTaps; tap++)
                {
                    sum = AddProduct(sum, history[center - tap], weights[3 * tap + phase]);
                    sum = AddProduct(sum, history[center + tap + 1], weights[3 * tap + 3 - phase]);
                }
                history[offset + i] = RoundToHighWord(sum);
            }
        }

        private void WriteInnovation(int positions, int signs, int pitch, Span<short> innovation)
        {
            innovation.Clear();
            innovation[(positions & 7) * 5] = Pulse(signs, 0);
            innovation[((positions >> 3) & 7) * 5 + 1] = Pulse(signs, 1);
            innovation[((positions >> 6) & 7) * 5 + 2] = Pulse(signs, 2);
            innovation[(positions >> 10) * 5 + 3 + ((positions >> 9) & 1)] = Pulse(signs, 3);
            for (int i = pitch; i < innovation.Length; i++)
            {
                innovation[i] = Clip16(innovation[i] + MultiplyQ15(innovation[i - pitch], 2 * sharpening));
            }
        }

        private ushort NextRandom()
        {
            random = unchecked((ushort)(random * 31821 + 13849));
            return random;
        }

        private static short Pulse(int signs, int track) => (short)((signs & (1 << track)) != 0 ? 8191 : -8192);
    }
}
