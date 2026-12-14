// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729Codebook;
using static Mediana.Codecs.G729.G729EncoderFilters;

namespace Mediana.Codecs.G729
{
    internal static class G729InnovationSearch
    {
        private const int Tracks = 5;
        private const int Pulses = 4;

        public static int Find(ReadOnlySpan<float> target, ReadOnlySpan<float> impulse, int pitch, int sharpening, out int signs)
        {
            Span<float> harmonicImpulse = stackalloc float[SubframeSamples];
            impulse.CopyTo(harmonicImpulse);
            float beta = sharpening / 16384f;
            for (int i = pitch; i < harmonicImpulse.Length; i++)
            {
                harmonicImpulse[i] += beta * harmonicImpulse[i - pitch];
            }

            Span<float> correlation = stackalloc float[SubframeSamples];
            BackwardTarget(target, harmonicImpulse, correlation);
            Span<float> gram = stackalloc float[SubframeSamples * SubframeSamples];
            BuildGram(harmonicImpulse, gram);
            for (int i = 0; i < SubframeSamples; i++)
            {
                float sign = correlation[i] < 0 ? -1 : 1;
                for (int j = 0; j < SubframeSamples; j++)
                {
                    gram[i * SubframeSamples + j] *= correlation[j] < 0 ? -sign : sign;
                }
            }

            Span<int> best = stackalloc int[Pulses];
            float score = -1;
            for (int fourth = 3; fourth < Tracks; fourth++)
            {
                Search(correlation, gram, 0, 1, 2, fourth, best, ref score);
                Search(correlation, gram, 2, fourth, 0, 1, best, ref score);
            }

            signs = 0;
            for (int pulse = 0; pulse < Pulses; pulse++)
            {
                if (correlation[best[pulse]] >= 0)
                {
                    signs |= 1 << pulse;
                }
            }

            return best[0] / Tracks | ((best[1] / Tracks) << 3) | ((best[2] / Tracks) << 6) |
                ((best[3] % Tracks - 3) << 9) | ((best[3] / Tracks) << 10);
        }

        private static void BuildGram(ReadOnlySpan<float> impulse, Span<float> gram)
        {
            for (int column = 0; column < SubframeSamples; column++)
            {
                gram[column] = gram[column * SubframeSamples] = Dot(impulse[column..], impulse);
            }
            for (int row = 1; row < SubframeSamples; row++)
            {
                for (int column = row; column < SubframeSamples; column++)
                {
                    float value = gram[(row - 1) * SubframeSamples + column - 1] -
                        impulse[SubframeSamples - row] * impulse[SubframeSamples - column];
                    gram[row * SubframeSamples + column] = value;
                    gram[column * SubframeSamples + row] = value;
                }
            }
        }

        private static void Search(ReadOnlySpan<float> correlation, ReadOnlySpan<float> gram, int trackA, int trackB,
            int trackC, int trackD, Span<int> best, ref float bestScore)
        {
            int first = trackA;
            int second = trackB;
            float pairScore = -1;
            float pairCorrelation = 0;
            float pairEnergy = 0;
            for (int a = trackA; a < SubframeSamples; a += Tracks)
            {
                float aCorrelation = MathF.Abs(correlation[a]);
                float aEnergy = gram[a * (SubframeSamples + 1)];
                for (int b = trackB; b < SubframeSamples; b += Tracks)
                {
                    float sum = aCorrelation + MathF.Abs(correlation[b]);
                    float energy = aEnergy + gram[b * (SubframeSamples + 1)] + 2 * gram[a * SubframeSamples + b];
                    float score = sum * sum / MathF.Max(1e-12f, energy);
                    if (score > pairScore)
                    {
                        pairScore = score;
                        first = a;
                        second = b;
                        pairCorrelation = sum;
                        pairEnergy = energy;
                    }
                }
            }

            for (int c = trackC; c < SubframeSamples; c += Tracks)
            {
                float sum = pairCorrelation + MathF.Abs(correlation[c]);
                float energy = pairEnergy + gram[c * (SubframeSamples + 1)] +
                    2 * (gram[first * SubframeSamples + c] + gram[second * SubframeSamples + c]);
                for (int d = trackD; d < SubframeSamples; d += Tracks)
                {
                    float finalCorrelation = sum + MathF.Abs(correlation[d]);
                    float finalEnergy = energy + gram[d * (SubframeSamples + 1)] + 2 *
                        (gram[first * SubframeSamples + d] + gram[second * SubframeSamples + d] + gram[c * SubframeSamples + d]);
                    float score = finalCorrelation * finalCorrelation / MathF.Max(1e-12f, finalEnergy);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best[Math.Min(trackA, 3)] = first;
                        best[Math.Min(trackB, 3)] = second;
                        best[Math.Min(trackC, 3)] = c;
                        best[Math.Min(trackD, 3)] = d;
                    }
                }
            }
        }
    }
}
