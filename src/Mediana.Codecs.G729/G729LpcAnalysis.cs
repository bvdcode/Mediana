// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729EncoderFilters;

namespace Mediana.Codecs.G729
{
    internal class G729LpcAnalysis
    {
        public const int WindowSamples = 240;
        public const int DelaySamples = 40;
        private const int Order = G729SpectralState.Order;
        private const int GridSize = 64;
        private const int RootIterations = 8;
        private static readonly float[] window = CreateWindow();
        private static readonly float[] grid = CreateGrid();
        private static readonly float[] lagWindow = CreateLagWindow();

        private readonly float[] lastFrequencies = new float[Order];
        private float input1;
        private float input2;
        private float output1;
        private float output2;

        public G729LpcAnalysis() => Reset();

        public void Preprocess(ReadOnlySpan<short> pcm, Span<float> output)
        {
            for (int i = 0; i < pcm.Length; i++)
            {
                float current = pcm[i];
                float filtered = 0.46363718f * (current + input2) - 0.92724705f * input1 +
                    1.9059465f * output1 - 0.9114024f * output2;
                input2 = input1;
                input1 = current;
                output2 = output1;
                output1 = filtered;
                output[i] = filtered;
            }
        }

        public void Analyze(ReadOnlySpan<float> speech, Span<float> frequencies)
        {
            Span<float> windowed = stackalloc float[WindowSamples];
            for (int i = 0; i < WindowSamples; i++)
            {
                windowed[i] = speech[i] * window[i];
            }

            Span<float> correlations = stackalloc float[Order + 1];
            correlations[0] = 1.0001f * MathF.Max(1f, Dot(windowed, windowed));
            for (int lag = 1; lag <= Order; lag++)
            {
                correlations[lag] = lagWindow[lag - 1] * Dot(windowed[lag..], windowed);
            }

            Span<float> coefficients = stackalloc float[Order + 1];
            SolvePrediction(correlations, coefficients);
            if (FindSpectralRoots(coefficients, frequencies))
            {
                frequencies.CopyTo(lastFrequencies);
            }
            else
            {
                lastFrequencies.CopyTo(frequencies);
            }
        }

        public void Reset()
        {
            input1 = input2 = output1 = output2 = 0;
            for (int i = 0; i < Order; i++)
            {
                lastFrequencies[i] = MathF.PI * (i + 1) / (Order + 1);
            }
        }

        private static void SolvePrediction(ReadOnlySpan<float> correlations, Span<float> coefficients)
        {
            float error = correlations[0];
            coefficients[0] = 1;
            for (int order = 1; order <= Order; order++)
            {
                float sum = correlations[order];
                for (int i = 1; i < order; i++)
                {
                    sum += coefficients[i] * correlations[order - i];
                }
                float reflection = Math.Clamp(-sum / error, -0.999f, 0.999f);
                for (int i = 1, end = order - 1; i <= end; i++, end--)
                {
                    float left = coefficients[i];
                    float right = coefficients[end];
                    coefficients[i] = left + reflection * right;
                    coefficients[end] = right + reflection * left;
                }
                coefficients[order] = reflection;
                error *= 1 - reflection * reflection;
            }
        }

        private static bool FindSpectralRoots(ReadOnlySpan<float> coefficients, Span<float> frequencies)
        {
            Span<float> symmetric = stackalloc float[Order / 2 + 1];
            Span<float> antisymmetric = stackalloc float[Order / 2 + 1];
            symmetric[0] = antisymmetric[0] = 1;
            for (int i = 1; i <= Order / 2; i++)
            {
                symmetric[i] = coefficients[i] + coefficients[Order + 1 - i] - symmetric[i - 1];
                antisymmetric[i] = coefficients[i] - coefficients[Order + 1 - i] + antisymmetric[i - 1];
            }

            int roots = 0;
            int point = 1;
            float left = grid[0];
            float value = Evaluate(symmetric, left);
            while (roots < Order && point < grid.Length)
            {
                ReadOnlySpan<float> polynomial = (roots & 1) == 0 ? symmetric : antisymmetric;
                float right = grid[point];
                float rightValue = Evaluate(polynomial, right);
                if ((value < 0) == (rightValue < 0) && rightValue != 0)
                {
                    left = right;
                    value = rightValue;
                    point++;
                    continue;
                }

                float root = Bisect(polynomial, left, right, value, rightValue);
                frequencies[roots++] = MathF.Acos(root);
                left = root;
                value = Evaluate((roots & 1) == 0 ? symmetric : antisymmetric, left);
            }
            return roots == Order;
        }

        private static float Bisect(ReadOnlySpan<float> polynomial, float left, float right, float leftValue, float rightValue)
        {
            for (int i = 0; i < RootIterations; i++)
            {
                float middle = (left + right) * 0.5f;
                float value = Evaluate(polynomial, middle);
                if ((value < 0) == (leftValue < 0))
                {
                    left = middle;
                    leftValue = value;
                }
                else
                {
                    right = middle;
                    rightValue = value;
                }
            }
            float denominator = rightValue - leftValue;
            return denominator == 0f ? (left + right) * 0.5f : left - leftValue * (right - left) / denominator;
        }

        private static float Evaluate(ReadOnlySpan<float> polynomial, float argument)
        {
            float older = 1f;
            float previous = 2 * argument + polynomial[1];
            for (int i = 2; i < polynomial.Length - 1; i++)
            {
                float current = 2 * argument * previous - older + polynomial[i];
                older = previous;
                previous = current;
            }
            return argument * previous - older + 0.5f * polynomial[^1];
        }

        private static float[] CreateWindow()
        {
            float[] values = new float[WindowSamples];
            const int Crossover = WindowSamples - DelaySamples;
            for (int i = 0; i < Crossover; i++)
            {
                values[i] = 0.54f - 0.46f * MathF.Cos(2 * MathF.PI * i / 399);
            }
            for (int i = Crossover; i < WindowSamples; i++)
            {
                values[i] = MathF.Cos(2 * MathF.PI * (i - Crossover) / 159);
            }
            return values;
        }

        private static float[] CreateGrid()
        {
            float[] values = new float[GridSize + 1];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = MathF.Cos(MathF.PI * i / GridSize);
            }
            return values;
        }

        private static float[] CreateLagWindow()
        {
            float[] values = new float[Order];
            for (int i = 0; i < Order; i++)
            {
                float angle = 2 * MathF.PI * 60 * (i + 1) / 8000;
                values[i] = MathF.Exp(-0.5f * angle * angle);
            }
            return values;
        }
    }
}
