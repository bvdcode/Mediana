// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G722
{
    internal class G722QuadratureFilter
    {
        private const int Taps = 12;
        private const int HistorySamples = 2 * Taps;
        private static ReadOnlySpan<short> EvenCoefficients => [3, -11, 12, 32, -210, 951, 3876, -805, 362, -156, 53, -11];
        private readonly short[] history = new short[2 * HistorySamples];
        private int position;

        public void Push(int first, int second, out int even, out int odd)
        {
            history[position] = history[position + HistorySamples] = (short)first;
            history[position + 1] = history[position + HistorySamples + 1] = (short)second;
            position += 2;
            if (position == HistorySamples)
            {
                position = 0;
            }

            ReadOnlySpan<short> samples = history.AsSpan(position, HistorySamples);
            ReadOnlySpan<short> coefficients = EvenCoefficients;
            even = 0;
            odd = 0;
            for (int tap = 0; tap < Taps; tap++)
            {
                even += samples[2 * tap] * coefficients[tap];
                odd += samples[2 * tap + 1] * coefficients[Taps - 1 - tap];
            }
        }

        public void Reset()
        {
            history.AsSpan().Clear();
            position = 0;
        }
    }
}
