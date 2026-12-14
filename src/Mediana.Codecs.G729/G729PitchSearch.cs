// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729Codebook;

namespace Mediana.Codecs.G729
{
    internal static class G729PitchSearch
    {
        public static int OpenLoop(ReadOnlySpan<float> weightedSpeech)
        {
            int low = FindPeak(weightedSpeech, MinimumPitch, 39, 1, out float shortScore);
            int middle = FindPeak(weightedSpeech, 40, 79, 1, out float mediumScore);
            int high = FindPeak(weightedSpeech, 80, MaximumPitch, 2, out _);
            high = FindPeak(weightedSpeech, Math.Max(80, high - 1), Math.Min(MaximumPitch, high + 1), 1, out float longScore);
            if (IsHarmonic(high, middle))
            {
                mediumScore += 0.25f * longScore;
            }
            if (IsHarmonic(high, low) || IsHarmonic(middle, low))
            {
                shortScore += 0.25f * MathF.Max(mediumScore, longScore);
            }

            int lag = longScore > mediumScore ? high : middle;
            return shortScore >= MathF.Max(mediumScore, longScore) ? low : lag;
        }

        public static int ClosedLoop(Span<short> excitation, int offset, ReadOnlySpan<float> backwardTarget,
            int startingPitch, bool first, out int pitch, out int fraction)
        {
            int width = first ? 6 : 9;
            int firstLag = Math.Clamp(startingPitch - (first ? 3 : 5), MinimumPitch, MaximumPitch - width);
            pitch = firstLag;
            float maximum = float.NegativeInfinity;
            for (int lag = firstLag; lag <= firstLag + width; lag++)
            {
                float score = Correlation(excitation.Slice(offset - lag, SubframeSamples), backwardTarget);
                if (score > maximum)
                {
                    pitch = lag;
                    maximum = score;
                }
            }

            fraction = 0;
            if (!first || pitch < 85)
            {
                Span<short> best = stackalloc short[SubframeSamples];
                maximum = float.NegativeInfinity;
                for (int phase = -1; phase <= 1; phase++)
                {
                    PredictAdaptive(excitation, offset, pitch, phase);
                    ReadOnlySpan<short> adaptive = excitation.Slice(offset, SubframeSamples);
                    float score = Correlation(adaptive, backwardTarget);
                    if (score > maximum)
                    {
                        maximum = score;
                        fraction = phase;
                        adaptive.CopyTo(best);
                    }
                }
                best.CopyTo(excitation[offset..]);
            }
            else
            {
                PredictAdaptive(excitation, offset, pitch, 0);
            }

            return first
                ? pitch < 85 ? 3 * pitch - 58 + fraction : pitch + 112
                : 3 * (pitch - firstLag) + fraction + 2;
        }

        private static int FindPeak(ReadOnlySpan<float> signal, int first, int last, int step, out float normalized)
        {
            const int Frame = 2 * SubframeSamples;
            ReadOnlySpan<float> present = signal.Slice(MaximumPitch, Frame);
            int best = first;
            float maximum = float.NegativeInfinity;
            for (int lag = first; lag <= last; lag += step)
            {
                ReadOnlySpan<float> delayed = signal.Slice(MaximumPitch - lag, Frame);
                float correlation = 0;
                for (int i = 0; i < Frame; i += 2)
                {
                    correlation += present[i] * delayed[i];
                }
                if (correlation > maximum)
                {
                    maximum = correlation;
                    best = lag;
                }
            }

            ReadOnlySpan<float> peak = signal.Slice(MaximumPitch - best, Frame);
            float energy = 1;
            for (int i = 0; i < Frame; i += 2)
            {
                energy += peak[i] * peak[i];
            }
            normalized = MathF.Max(0, maximum) / MathF.Sqrt(energy);
            return best;
        }

        private static bool IsHarmonic(int longer, int shorter)
        {
            int multiple = (longer + shorter / 2) / shorter;
            return multiple is >= 2 and <= 4 && Math.Abs(longer - multiple * shorter) <= 3;
        }

        private static float Correlation(ReadOnlySpan<short> data, ReadOnlySpan<float> target)
        {
            float score = 0;
            for (int i = 0; i < data.Length; i++)
            {
                score += data[i] * target[i];
            }
            return score;
        }
    }
}
