// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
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

        private static readonly short[] orderedTaps = CreateOrderedTaps();
        private static readonly int[] sampleBounds = CreateSampleBounds();

        public static void PredictAdaptive(Span<short> history, int offset, int pitch, int fraction)
        {
            int phase = -fraction;
            int sample = offset - pitch;
            if (phase < 0)
            {
                phase += 3;
                sample--;
            }

            int i = 0;
            if (Sse2.IsSupported)
            {
                i = PredictAdaptiveBounded(history, offset, sample, phase);
            }

            ReadOnlySpan<short> weights = FractionalPitchWeights;
            for (; i < SubframeSamples; i++)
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

        private static int PredictAdaptiveBounded(Span<short> history, int offset, int center, int phase)
        {
            const int FilterSize = 2 * InterpolationTaps;
            Span<short> samples = history.Slice(center - InterpolationTaps + 1, SubframeSamples + FilterSize - 1);
            int bound = sampleBounds[phase];
            foreach (short sample in samples)
            {
                if (Math.Abs((int)sample) > bound)
                {
                    return 0;
                }
            }

            int start = phase * FilterSize;
            ref short tap = ref orderedTaps[start];
            Vector128<short> first = Vector128.LoadUnsafe(ref tap);
            Vector128<short> second = Vector128.LoadUnsafe(ref tap, 8);
            int tail0 = orderedTaps[start + 16];
            int tail1 = orderedTaps[start + 17];
            int tail2 = orderedTaps[start + 18];
            int tail3 = orderedTaps[start + 19];
            ref short head = ref MemoryMarshal.GetReference(samples);
            for (int i = 0; i < SubframeSamples; i++)
            {
                Vector128<short> a = Vector128.LoadUnsafe(ref head, (nuint)i);
                Vector128<short> b = Vector128.LoadUnsafe(ref head, (nuint)(i + 8));
                int dot = Vector128.Sum(Sse2.MultiplyAddAdjacent(a, first) + Sse2.MultiplyAddAdjacent(b, second));
                dot += samples[i + 16] * tail0 + samples[i + 17] * tail1 +
                    samples[i + 18] * tail2 + samples[i + 19] * tail3;
                short value = RoundToHighWord(2 * dot);
                history[offset + i] = value;
                if (Math.Abs((int)value) > bound)
                {
                    return i + 1;
                }
            }
            return SubframeSamples;
        }

        private static short[] CreateOrderedTaps()
        {
            const int FilterSize = 2 * InterpolationTaps;
            ReadOnlySpan<short> weights = FractionalPitchWeights;
            short[] taps = new short[3 * FilterSize];
            for (int phase = 0; phase < 3; phase++)
            {
                Span<short> row = taps.AsSpan(phase * FilterSize, FilterSize);
                for (int i = 0; i < InterpolationTaps; i++)
                {
                    row[InterpolationTaps - i - 1] = weights[3 * i + phase];
                    row[InterpolationTaps + i] = weights[3 * i + 3 - phase];
                }
            }
            return taps;
        }

        private static int[] CreateSampleBounds()
        {
            const int FilterSize = 2 * InterpolationTaps;
            int[] bounds = new int[3];
            for (int phase = 0; phase < bounds.Length; phase++)
            {
                int sum = 0;
                foreach (short tap in orderedTaps.AsSpan(phase * FilterSize, FilterSize))
                {
                    sum += Math.Abs((int)tap);
                }
                bounds[phase] = int.MaxValue / (2 * sum);
            }
            return bounds;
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
