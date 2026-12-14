// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.G722
{
    internal class G722QuadratureFilter
    {
        private const int Taps = 12;
        private const int HistorySamples = 2 * Taps;
        private static ReadOnlySpan<short> EvenCoefficients => [3, -11, 12, 32, -210, 951, 3876, -805, 362, -156, 53, -11];
        private static readonly Vector128<short> evenHead = CreateWeights(0, odd: false);
        private static readonly Vector128<short> evenMiddle = CreateWeights(4, odd: false);
        private static readonly Vector128<short> evenTail = CreateWeights(8, odd: false);
        private static readonly Vector128<short> oddHead = CreateWeights(0, odd: true);
        private static readonly Vector128<short> oddMiddle = CreateWeights(4, odd: true);
        private static readonly Vector128<short> oddTail = CreateWeights(8, odd: true);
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
            if (Sse2.IsSupported)
            {
                FilterSse2(samples, out even, out odd);
                return;
            }

            ReadOnlySpan<short> coefficients = EvenCoefficients;
            even = 0;
            odd = 0;
            for (int tap = 0; tap < Taps; tap++)
            {
                even += samples[2 * tap] * coefficients[tap];
                odd += samples[2 * tap + 1] * coefficients[Taps - 1 - tap];
            }
        }

        private static Vector128<short> CreateWeights(int firstTap, bool odd)
        {
            ReadOnlySpan<short> coefficients = EvenCoefficients;
            Span<short> weights = stackalloc short[Vector128<short>.Count];
            weights.Clear();
            int lane = odd ? 1 : 0;
            for (int i = 0; i < weights.Length / 2; i++)
            {
                int tap = firstTap + i;
                weights[2 * i + lane] = coefficients[odd ? Taps - 1 - tap : tap];
            }
            return Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(weights));
        }

        private static void FilterSse2(ReadOnlySpan<short> samples, out int even, out int odd)
        {
            ref short start = ref MemoryMarshal.GetReference(samples);
            Vector128<short> head = Vector128.LoadUnsafe(ref start);
            Vector128<short> middle = Vector128.LoadUnsafe(ref start, 8);
            Vector128<short> tail = Vector128.LoadUnsafe(ref start, 16);
            even = Vector128.Sum(Sse2.MultiplyAddAdjacent(head, evenHead) +
                Sse2.MultiplyAddAdjacent(middle, evenMiddle) + Sse2.MultiplyAddAdjacent(tail, evenTail));
            odd = Vector128.Sum(Sse2.MultiplyAddAdjacent(head, oddHead) +
                Sse2.MultiplyAddAdjacent(middle, oddMiddle) + Sse2.MultiplyAddAdjacent(tail, oddTail));
        }

        public void Reset()
        {
            history.AsSpan().Clear();
            position = 0;
        }
    }
}
