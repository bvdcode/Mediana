// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal static class G729Codebook
    {
        public const int SubframeSamples = 40;
        public const int MinimumPitch = 20;
        public const int MaximumPitch = 143;
        public const int MinimumSharpening = 3277;
        public const int MaximumSharpening = 13017;
        private const int InterpolationTaps = 10;
        public const int HistorySamples = MaximumPitch + InterpolationTaps + 1;

        private static ReadOnlySpan<short> FractionalPitchWeights =>
        [
            29443, 25207, 14701, 3143, -4402, -5850, -2783, 1211, 3130, 2259, 0, -1652,
            -1666, -464, 756, 1099, 550, -245, -634, -451, 0, 308, 296, 78, -120,
            -165, -79, 34, 91, 70, 0
        ];

        public static void PredictAdaptive(Span<short> history, int offset, int pitch, int fraction)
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

        public static void WriteInnovation(int positions, int signs, int pitch, int sharpening, Span<short> innovation)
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

        public static void Combine(Span<short> adaptive, ReadOnlySpan<short> innovation, int pitchGain, int innovationGain)
        {
            for (int i = 0; i < adaptive.Length; i++)
            {
                int scaled = AddProduct(DoubledProduct(adaptive[i], pitchGain), innovation[i], innovationGain);
                adaptive[i] = RoundToHighWord(ShiftSaturating(scaled, 1));
            }
        }

        private static short Pulse(int signs, int track) => (short)((signs & (1 << track)) != 0 ? 8191 : -8192);
    }
}
