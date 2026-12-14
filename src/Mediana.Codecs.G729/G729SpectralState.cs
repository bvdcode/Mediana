// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using static Mediana.Codecs.G729.G729FixedPoint;

namespace Mediana.Codecs.G729
{
    internal class G729SpectralState
    {
        public const int Order = 10;
        private const int HistoryFrames = 4;
        private static ReadOnlySpan<short> InitialFrequencies => [2339, 4679, 7018, 9358, 11698, 14037, 16377, 18717, 21056, 23396];
        private static ReadOnlySpan<short> InitialPairs => [30000, 26000, 21000, 15000, 8000, 0, -8000, -15000, -21000, -26000];

        private readonly short[] predictionHistory = new short[HistoryFrames * Order];
        private readonly short[] lastFrequencies = new short[Order];
        private readonly short[] lastPairs = new short[Order];
        private int lastMode;

        public G729SpectralState() => Reset();

        public void Reset()
        {
            for (int i = 0; i < HistoryFrames; i++)
            {
                InitialFrequencies.CopyTo(predictionHistory.AsSpan(i * Order));
            }
            InitialFrequencies.CopyTo(lastFrequencies);
            InitialPairs.CopyTo(lastPairs);
            lastMode = 0;
        }

        public void Decode(G729Frame frame, bool erased, Span<short> first, Span<short> second)
        {
            Span<short> elementary = stackalloc short[Order];
            if (erased)
            {
                ReconstructErasedVector(elementary);
            }
            else
            {
                lastMode = frame.SpectralMode;
                ReadIndices(frame, elementary);
                ComposeFrequencies(elementary);
            }
            predictionHistory.AsSpan(0, (HistoryFrames - 1) * Order).CopyTo(predictionHistory.AsSpan(Order));
            elementary.CopyTo(predictionHistory);

            Span<short> current = stackalloc short[Order];
            Span<short> midpoint = stackalloc short[Order];
            ReadOnlySpan<short> cosine = G729SpectralTables.Cosine;
            ReadOnlySpan<short> slope = G729SpectralTables.CosineSlope;
            for (int i = 0; i < Order; i++)
            {
                int frequency = MultiplyQ15(lastFrequencies[i], 20861);
                int band = Math.Min(frequency >> 8, 63);
                current[i] = Clip16(cosine[band] + (slope[band] * (frequency & 255) >> 12));
                midpoint[i] = (short)((lastPairs[i] >> 1) + (current[i] >> 1));
            }
            ExpandPairs(midpoint, first);
            ExpandPairs(current, second);
            current.CopyTo(lastPairs);
        }

        public void GetQuantizationTarget(int mode, ReadOnlySpan<float> frequencies, Span<float> target, Span<float> contribution)
        {
            ReadOnlySpan<short> predictor = G729SpectralTables.Predictor.Slice(mode * HistoryFrames * Order, HistoryFrames * Order);
            ReadOnlySpan<short> weight = G729SpectralTables.InnovationWeight.Slice(mode * Order, Order);
            for (int i = 0; i < Order; i++)
            {
                int sum = 0;
                for (int frame = 0; frame < HistoryFrames; frame++)
                {
                    int index = frame * Order + i;
                    sum += predictionHistory[index] * predictor[index];
                }
                target[i] = (frequencies[i] * (8192f * 32768f) - sum) / weight[i];
                contribution[i] = weight[i] / 32768f;
            }
        }

        private static void ReadIndices(G729Frame frame, Span<short> elementary)
        {
            ReadOnlySpan<short> first = G729SpectralTables.FirstStage.Slice(frame.SpectralIndex * Order, Order);
            ReadOnlySpan<short> lower = G729SpectralTables.SplitStage.Slice((frame.SplitIndices >> 5) * Order, Order / 2);
            ReadOnlySpan<short> upper = G729SpectralTables.SplitStage.Slice((frame.SplitIndices & 31) * Order + Order / 2, Order / 2);
            for (int i = 0; i < Order / 2; i++)
            {
                elementary[i] = Clip16(first[i] + lower[i]);
                elementary[i + Order / 2] = Clip16(first[i + Order / 2] + upper[i]);
            }
            SpacePairs(elementary, 10);
            SpacePairs(elementary, 5);
        }

        internal static void SpacePairs(Span<short> vector, int gap)
        {
            for (int i = 1; i < vector.Length; i++)
            {
                int overlap = (vector[i - 1] - vector[i] + gap) >> 1;
                if (overlap > 0)
                {
                    vector[i - 1] = Clip16(vector[i - 1] - overlap);
                    vector[i] = Clip16(vector[i] + overlap);
                }
            }
        }

        private void ComposeFrequencies(ReadOnlySpan<short> vector)
        {
            ReadOnlySpan<short> predictor = G729SpectralTables.Predictor.Slice(lastMode * HistoryFrames * Order, HistoryFrames * Order);
            ReadOnlySpan<short> weight = G729SpectralTables.InnovationWeight.Slice(lastMode * Order, Order);
            for (int i = 0; i < Order; i++)
            {
                int sum = DoubledProduct(vector[i], weight[i]);
                for (int frame = 0; frame < HistoryFrames; frame++)
                {
                    int coefficient = frame * Order + i;
                    sum = AddProduct(sum, predictionHistory[coefficient], predictor[coefficient]);
                }
                lastFrequencies[i] = (short)(sum >> 16);
            }
            for (int i = 1; i < Order; i++)
            {
                if (lastFrequencies[i - 1] > lastFrequencies[i])
                {
                    (lastFrequencies[i - 1], lastFrequencies[i]) = (lastFrequencies[i], lastFrequencies[i - 1]);
                }
            }
            lastFrequencies[0] = Math.Max(lastFrequencies[0], (short)40);
            for (int i = 1; i < Order; i++)
            {
                lastFrequencies[i] = Math.Max(lastFrequencies[i], Clip16(lastFrequencies[i - 1] + 321));
            }
            lastFrequencies[Order - 1] = Math.Min(lastFrequencies[Order - 1], (short)25681);
        }

        private void ReconstructErasedVector(Span<short> vector)
        {
            ReadOnlySpan<short> predictor = G729SpectralTables.Predictor.Slice(lastMode * HistoryFrames * Order, HistoryFrames * Order);
            ReadOnlySpan<short> inverseWeight = G729SpectralTables.InverseInnovationWeight.Slice(lastMode * Order, Order);
            for (int i = 0; i < Order; i++)
            {
                int sum = lastFrequencies[i] << 16;
                for (int frame = 0; frame < HistoryFrames; frame++)
                {
                    int coefficient = frame * Order + i;
                    sum = SubtractProduct(sum, predictionHistory[coefficient], predictor[coefficient]);
                }
                vector[i] = (short)(ShiftSaturating(DoubledProduct(sum >> 16, inverseWeight[i]), 3) >> 16);
            }
        }

        private static void ExpandPairs(ReadOnlySpan<short> pairs, Span<short> coefficients)
        {
            Span<int> symmetric = stackalloc int[Order / 2 + 1];
            Span<int> antisymmetric = stackalloc int[Order / 2 + 1];
            ExpandPolynomial(pairs, 0, symmetric);
            ExpandPolynomial(pairs, 1, antisymmetric);
            coefficients[0] = 4096;
            for (int i = 1; i < symmetric.Length; i++)
            {
                int even = Clip32((long)symmetric[i] + symmetric[i - 1]);
                int odd = Clip32((long)antisymmetric[i] - antisymmetric[i - 1]);
                coefficients[i] = (short)RoundShiftRight(Clip32((long)even + odd), 13);
                coefficients[Order + 1 - i] = (short)RoundShiftRight(Clip32((long)even - odd), 13);
            }
        }

        private static void ExpandPolynomial(ReadOnlySpan<short> pairs, int parity, Span<int> polynomial)
        {
            polynomial[0] = 1 << 24;
            polynomial[1] = -pairs[parity] << 10;
            for (int order = 2; order < polynomial.Length; order++)
            {
                int root = pairs[(order - 1) * 2 + parity];
                polynomial[order] = polynomial[order - 2];
                for (int i = order; i >= 2; i--)
                {
                    int product = ShiftSaturating(MultiplySplit(polynomial[i - 1], root), 1);
                    int sum = Clip32((long)polynomial[i] + polynomial[i - 2]);
                    polynomial[i] = Clip32((long)sum - product);
                }
                polynomial[1] = SubtractProduct(polynomial[1], root, 512);
            }
        }
    }
}
