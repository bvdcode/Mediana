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
        private const double IntegerBias = 3L << 51;

        internal static int Fit(ReadOnlySpan<long> samples, int wasted, int precision, Span<long> scratch,
            Span<long> residualScratch, Span<int> quantized, out int shift, CancellationToken token)
        {
            shift = 0;
            if (samples.Length < 2 * MaximumOrder) { return 0; }

            Span<double> signal = MemoryMarshal.Cast<long, double>(scratch[..samples.Length]);
            Span<double> windowed = MemoryMarshal.Cast<long, double>(residualScratch[..samples.Length]);
            double step = 2.0 / (samples.Length - 1);
            for (int i = 0; i < signal.Length; i++)
            {
                double sample = samples[i] >> wasted;
                double position = i * step - 1;
                signal[i] = sample;
                windowed[i] = sample * (1 - position * position);
            }
            Span<double> correlation = stackalloc double[MaximumOrder + 1];
            for (int lag = 0; lag <= MaximumOrder; lag++)
            {
                token.ThrowIfCancellationRequested();
                correlation[lag] = Dot(windowed[..(windowed.Length - lag)], windowed[lag..]);
            }

            Span<double> coefficients = stackalloc double[MaximumOrder];
            Span<double> previous = stackalloc double[MaximumOrder];
            Span<double> best = stackalloc double[MaximumOrder];
            double error = correlation[0];
            double bestCost = double.PositiveInfinity;
            int bestOrder = 0;
            for (int order = 1; order <= MaximumOrder; order++)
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

        internal static long StoreResiduals(ReadOnlySpan<double> signal, int start, ReadOnlySpan<int> coefficients,
            int shift, Span<long> residuals, CancellationToken token)
        {
            int offset = 0;
            long total = 0;
            if (Vector.IsHardwareAccelerated)
            {
                ref readonly double source = ref MemoryMarshal.GetReference(signal);
                ref long output = ref MemoryMarshal.GetReference(residuals);
                Vector<long> sum = Vector<long>.Zero;
                Vector<long> limit = new(uint.MaxValue - 1L);
                Span<Vector<double>> taps = stackalloc Vector<double>[coefficients.Length];
                for (int i = 0; i < taps.Length; i++)
                {
                    taps[i] = new Vector<double>(coefficients[i]);
                }
                int lanes = Vector<double>.Count;
                for (; offset <= residuals.Length - lanes; offset += lanes)
                {
                    if ((offset & 255) == 0) { token.ThrowIfCancellationRequested(); }
                    int index = start + offset;
                    Vector<double> prediction = Vector<double>.Zero;
                    for (int tap = 0; tap < taps.Length; tap++)
                    {
                        Vector<double> history = Vector.LoadUnsafe(in source, (nuint)(index - tap - 1));
                        prediction += history * taps[tap];
                    }
                    Vector<long> sample = ToExactInt64(Vector.LoadUnsafe(in source, (nuint)index));
                    Vector<long> difference = sample - (ToExactInt64(prediction) >> shift);
                    Vector<long> folded = (difference << 1) ^ (difference >> 63);
                    if (Vector.GreaterThanAny(folded, limit)) { return -1; }

                    folded.StoreUnsafe(ref output, (nuint)offset);
                    sum += folded;
                }
                total = Vector.Sum(sum);
            }
            for (; offset < residuals.Length; offset++)
            {
                if ((offset & 255) == 0) { token.ThrowIfCancellationRequested(); }
                int index = start + offset;
                double prediction = 0;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    prediction += signal[index - tap - 1] * coefficients[tap];
                }
                long difference = (long)signal[index] - ((long)prediction >> shift);
                long folded = (difference << 1) ^ (difference >> 63);
                if (folded >= uint.MaxValue) { return -1; }

                residuals[offset] = folded;
                total += folded;
            }
            return total;
        }

        private static Vector<long> ToExactInt64(Vector<double> integers) =>
            Vector.AsVectorInt64(integers + new Vector<double>(IntegerBias)) -
            new Vector<long>(BitConverter.DoubleToInt64Bits(IntegerBias));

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
