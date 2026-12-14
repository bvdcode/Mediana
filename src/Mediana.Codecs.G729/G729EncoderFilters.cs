// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.G729
{
    internal static class G729EncoderFilters
    {
        private const int Order = G729SpectralState.Order;

        public static float Dot(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
        {
            int i = 0;
            float sum = 0;
            if (Vector.IsHardwareAccelerated && left.Length >= Vector<float>.Count)
            {
                Vector<float> accumulator = Vector<float>.Zero;
                for (; i <= left.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    accumulator += new Vector<float>(left[i..]) * new Vector<float>(right[i..]);
                }
                sum = Vector.Sum(accumulator);
            }
            for (; i < left.Length; i++)
            {
                sum += left[i] * right[i];
            }
            return sum;
        }

        public static float Residual(ReadOnlySpan<float> recent, ReadOnlySpan<float> reversed)
        {
            float sum = recent[Order];
            for (int i = 0; i < Order; i++)
            {
                sum += recent[i] * reversed[i];
            }
            return sum;
        }

        public static void Synthesize(ReadOnlySpan<float> reversed, ReadOnlySpan<float> input, Span<float> signal)
        {
            for (int i = 0; i < input.Length; i++)
            {
                signal[i + Order] = input[i] - Dot(reversed, signal.Slice(i, Order));
            }
        }

        public static void BackwardTarget(ReadOnlySpan<float> target, ReadOnlySpan<float> impulse, Span<float> correlation)
        {
            for (int i = 0; i < correlation.Length; i++)
            {
                correlation[i] = Dot(target[i..], impulse);
            }
        }

        public static void WeightedImpulse(ReadOnlySpan<float> reversed, Span<float> response)
        {
            Span<float> unit = stackalloc float[G729Codebook.SubframeSamples];
            unit.Clear();
            unit[0] = 1f;
            Span<float> filtered = stackalloc float[Order + G729Codebook.SubframeSamples];
            filtered[..Order].Clear();
            Synthesize(reversed, unit, filtered);
            filtered[Order..].CopyTo(response);
        }
    }
}
