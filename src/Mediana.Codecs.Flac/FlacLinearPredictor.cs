// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Flac
{
    internal static class FlacLinearPredictor
    {
        internal const int MaximumOrder = 8;
        internal const int CoefficientBits = 15;
        private const int MaximumShift = 15;

        internal static int Fit(ReadOnlySpan<long> samples, int wasted, int precision, Span<long> scratch,
            Span<int> quantized, out int shift, CancellationToken token)
        {
            shift = 0;
            int limit = Math.Min(MaximumOrder, samples.Length - 1);
            if (samples.Length < 2 * MaximumOrder) { return 0; }

            Span<double> signal = MemoryMarshal.Cast<long, double>(scratch[..samples.Length]);
            for (int i = 0; i < signal.Length; i++)
            {
                signal[i] = samples[i] >> wasted;
            }
            Span<double> correlation = stackalloc double[MaximumOrder + 1];
            for (int lag = 0; lag <= limit; lag++)
            {
                token.ThrowIfCancellationRequested();
                correlation[lag] = Dot(signal[..(signal.Length - lag)], signal[lag..]);
            }

            Span<double> coefficients = stackalloc double[MaximumOrder];
            Span<double> previous = stackalloc double[MaximumOrder];
            Span<double> best = stackalloc double[MaximumOrder];
            double error = correlation[0];
            double bestCost = double.PositiveInfinity;
            int bestOrder = 0;
            for (int order = 1; order <= limit; order++)
            {
                int history = order - 1;
                double unexplained = correlation[order];
                for (int i = 0; i < history; i++)
                {
                    unexplained -= coefficients[i] * correlation[history - i];
                }
                double reflection = unexplained / error;
                if (!double.IsFinite(reflection) || Math.Abs(reflection) >= 1) { break; }
                coefficients[..history].CopyTo(previous);
                for (int i = 0; i < history; i++)
                {
                    coefficients[i] = previous[i] - reflection * previous[history - i - 1];
                }
                coefficients[history] = reflection;
                error *= 1 - reflection * reflection;
                double variance = error / samples.Length;
                double cost = order * (precision + CoefficientBits) +
                    (samples.Length - order) * (1 + Math.Log2(1 + Math.Sqrt(variance)));
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestOrder = order;
                    coefficients[..order].CopyTo(best);
                }
            }
            if (bestOrder == 0) { return 0; }

            ReadOnlySpan<double> predictor = best[..bestOrder];
            double largest = 0;
            foreach (double coefficient in predictor)
            {
                largest = Math.Max(largest, Math.Abs(coefficient));
            }
            if (largest == 0) { return 0; }

            shift = Math.Clamp(CoefficientBits - 2 - Math.ILogB(largest), 0, MaximumShift);
            int scale = 1 << shift;
            int bound = 1 << (CoefficientBits - 1);
            double carry = 0;
            for (int i = 0; i < predictor.Length; i++)
            {
                double scaled = predictor[i] * scale + carry;
                int coefficient = Math.Clamp((int)Math.Round(scaled), -bound, bound - 1);
                quantized[i] = coefficient;
                carry = scaled - coefficient;
            }
            return bestOrder;
        }

        internal static long Predict(ReadOnlySpan<long> samples, int index, ReadOnlySpan<int> coefficients, int wasted, int shift)
        {
            long sum = 0;
            for (int i = 0; i < coefficients.Length; i++)
            {
                sum += (samples[index - i - 1] >> wasted) * coefficients[i];
            }
            return sum >> shift;
        }

        private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
        {
            int offset = 0;
            double total = 0;
            if (Vector.IsHardwareAccelerated)
            {
                Vector<double> sum = Vector<double>.Zero;
                ref readonly double left = ref MemoryMarshal.GetReference(a);
                ref readonly double right = ref MemoryMarshal.GetReference(b);
                int lanes = Vector<double>.Count;
                for (; offset <= a.Length - lanes; offset += lanes)
                {
                    sum += Vector.LoadUnsafe(in left, (nuint)offset) * Vector.LoadUnsafe(in right, (nuint)offset);
                }
                total = Vector.Sum(sum);
            }
            for (; offset < a.Length; offset++)
            {
                total += a[offset] * b[offset];
            }
            return total;
        }
    }
}
