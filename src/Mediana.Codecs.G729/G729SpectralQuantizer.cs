// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G729
{
    internal static class G729SpectralQuantizer
    {
        private const int Order = G729SpectralState.Order;
        private const int HalfOrder = Order / 2;
        private const int SplitSize = 32;

        public static G729Frame Quantize(G729SpectralState state, ReadOnlySpan<float> frequencies)
        {
            Span<float> frequencyWeights = stackalloc float[Order];
            SetFrequencyWeights(frequencies, frequencyWeights);
            Span<float> target = stackalloc float[Order];
            Span<float> contribution = stackalloc float[Order];
            Span<float> weights = stackalloc float[Order];
            Span<short> codeword = stackalloc short[Order];
            float lowest = float.PositiveInfinity;
            G729Frame best = default;

            for (int mode = 0; mode < 2; mode++)
            {
                state.GetQuantizationTarget(mode, frequencies, target, contribution);
                for (int i = 0; i < Order; i++)
                {
                    weights[i] = frequencyWeights[i] * contribution[i] * contribution[i];
                }

                int coarse = FindCoarse(target);
                ReadOnlySpan<short> first = G729SpectralTables.FirstStage.Slice(coarse * Order, Order);
                int low = FindFine(first, target, weights, start: 0);
                int high = FindFine(first, target, weights, start: HalfOrder);
                BuildFine(first, low, 0, codeword[..HalfOrder]);
                BuildFine(first, high, HalfOrder, codeword[HalfOrder..]);
                G729SpectralState.SpacePairs(codeword, 10);
                G729SpectralState.SpacePairs(codeword, 5);
                float distance = Distortion(target, weights, codeword);
                if (distance < lowest)
                {
                    best = new(mode, coarse, low * SplitSize + high, false, default, default);
                    lowest = distance;
                }
            }

            return best;
        }

        private static int FindCoarse(ReadOnlySpan<float> target)
        {
            ReadOnlySpan<short> table = G729SpectralTables.FirstStage;
            float lowest = float.PositiveInfinity;
            int index = 0;
            for (int offset = 0; offset < table.Length; offset += Order)
            {
                ReadOnlySpan<short> candidate = table.Slice(offset, Order);
                float error = 0;
                for (int i = 0; i < Order; i++)
                {
                    float difference = target[i] - candidate[i];
                    error += difference * difference;
                }
                if (error < lowest)
                {
                    lowest = error;
                    index = offset / Order;
                }
            }
            return index;
        }

        private static int FindFine(ReadOnlySpan<short> first, ReadOnlySpan<float> target, ReadOnlySpan<float> weights, int start)
        {
            Span<short> candidate = stackalloc short[HalfOrder];
            ReadOnlySpan<float> wanted = target.Slice(start, HalfOrder);
            ReadOnlySpan<float> emphasis = weights.Slice(start, HalfOrder);
            float lowest = float.PositiveInfinity;
            int best = 0;
            for (int i = 0; i < SplitSize; i++)
            {
                BuildFine(first, i, start, candidate);
                G729SpectralState.SpacePairs(candidate, 10);
                float distance = Distortion(wanted, emphasis, candidate);
                if (distance < lowest)
                {
                    best = i;
                    lowest = distance;
                }
            }
            return best;
        }

        private static void BuildFine(ReadOnlySpan<short> first, int index, int start, Span<short> output)
        {
            ReadOnlySpan<short> second = G729SpectralTables.SplitStage.Slice(index * Order + start, HalfOrder);
            for (int i = 0; i < HalfOrder; i++)
            {
                output[i] = G729FixedPoint.Clip16(first[start + i] + second[i]);
            }
        }

        private static float Distortion(ReadOnlySpan<float> target, ReadOnlySpan<float> weights, ReadOnlySpan<short> vector)
        {
            float error = 0f;
            for (int i = 0; i < vector.Length; i++)
            {
                float difference = target[i] - vector[i];
                error += weights[i] * difference * difference;
            }
            return error;
        }

        private static void SetFrequencyWeights(ReadOnlySpan<float> frequencies, Span<float> weights)
        {
            weights[0] = Weight(frequencies[1] - 0.04f * MathF.PI);
            for (int i = 1; i < Order - 1; i++)
            {
                weights[i] = Weight(frequencies[i + 1] - frequencies[i - 1]);
            }
            weights[Order - 1] = Weight(0.92f * MathF.PI - frequencies[Order - 2]);
            weights[4] *= 1.2f;
            weights[5] *= 1.2f;
        }

        private static float Weight(float spacing)
        {
            float proximity = MathF.Min(0f, spacing - 1f);
            return 1f + 10f * proximity * proximity;
        }
    }
}
