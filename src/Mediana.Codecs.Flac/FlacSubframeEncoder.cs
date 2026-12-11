// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Flac
{
    internal static class FlacSubframeEncoder
    {
        private const int Constant = 0;
        private const int Verbatim = 1;
        private const int Fixed = 8;
        private const int MaximumOrder = 4;
        private const int MaximumPartitionOrder = 2;

        public static FlacSubframePlan Plan(ReadOnlySpan<long> samples, int depth, Span<long> scratch, CancellationToken token)
        {
            long variation = 0;
            long used = 0;
            long first = samples[0];
            foreach (long sample in samples)
            {
                variation |= first ^ sample;
                used |= sample;
            }
            if (variation == 0) { return new(Constant, depth, 0, 8 + depth); }

            int wasted = Math.Min(BitOperations.TrailingZeroCount((ulong)used), depth - 1);
            int precision = depth - wasted;
            FlacSubframePlan best = new(Verbatim, precision, wasted, 8 + wasted + samples.Length * precision);
            int order = ChooseOrder(samples, wasted, precision);
            Span<long> residual = scratch[..(samples.Length - order)];
            for (int i = order; i < samples.Length; i++)
            {
                if ((i & 255) == 0) { token.ThrowIfCancellationRequested(); }
                residual[i - order] = Fold((samples[i] >> wasted) - FlacFixedPredictor.Predict(samples, i, order, wasted));
            }
            best = PlanPartitions(best, residual, order, samples.Length, 0);
            int partitionCount = 1 << MaximumPartitionOrder;
            if (samples.Length % partitionCount == 0 && samples.Length / partitionCount > order)
            {
                best = PlanPartitions(best, residual, order, samples.Length, MaximumPartitionOrder);
            }
            return best;
        }

        public static void Write(ref MsbBitWriter bits, scoped ReadOnlySpan<long> samples, FlacSubframePlan plan, CancellationToken token)
        {
            bits.Write((uint)((plan.Type << 1) | (plan.WastedBits == 0 ? 0 : 1)), 8);
            if (plan.WastedBits != 0)
            {
                bits.WriteZeroes(plan.WastedBits - 1);
                bits.Write(1, 1);
            }
            if (plan.Type == Constant)
            {
                bits.WriteSigned(samples[0], plan.Precision);
                return;
            }
            int warmup = plan.Type == Verbatim ? samples.Length : plan.Type - Fixed;
            for (int i = 0; i < warmup; i++)
            {
                if ((i & 255) == 0) { token.ThrowIfCancellationRequested(); }
                bits.WriteSigned(samples[i] >> plan.WastedBits, plan.Precision);
            }
            if (plan.Type == Verbatim) { return; }

            bits.Write(plan.ParameterBits == 4 ? 0u : 1, 2);
            bits.Write((uint)plan.PartitionOrder, 4);
            int partitions = 1 << plan.PartitionOrder;
            int partitionSamples = samples.Length >> plan.PartitionOrder;
            for (int partition = 0; partition < partitions; partition++)
            {
                int k = (int)(plan.RiceParameters >> (partition * 5)) & 31;
                bits.Write((uint)k, plan.ParameterBits);
                int start = partition == 0 ? warmup : partition * partitionSamples;
                int end = (partition + 1) * partitionSamples;
                ulong mask = (1UL << k) - 1;
                for (int i = start; i < end; i++)
                {
                    if ((i & 255) == 0) { token.ThrowIfCancellationRequested(); }
                    long residual = (samples[i] >> plan.WastedBits) - FlacFixedPredictor.Predict(samples, i, warmup, plan.WastedBits);
                    ulong value = (ulong)Fold(residual);
                    bits.WriteZeroes(checked((int)(value >> k)));
                    bits.Write((mask + 1) | (value & mask), k + 1);
                }
            }
        }

        private static int ChooseOrder(ReadOnlySpan<long> samples, int wasted, int precision)
        {
            if (samples.Length <= MaximumOrder) { return 0; }
            Span<long> sums = stackalloc long[MaximumOrder + 1];
            sums.Clear();
            long p = samples[3] >> wasted;
            long q = samples[2] >> wasted;
            long r = samples[1] >> wasted;
            long s = samples[0] >> wasted;
            long d1 = p - q;
            long d2 = d1 - (q - r);
            long d3 = d2 - ((q - r) - (r - s));
            for (int i = MaximumOrder; i < samples.Length; i++)
            {
                long sample = samples[i] >> wasted;
                long first = sample - p;
                long second = first - d1;
                long third = second - d2;
                sums[0] += Fold(sample);
                sums[1] += Fold(first);
                sums[2] += Fold(second);
                sums[3] += Fold(third);
                sums[4] += Fold(third - d3);
                p = sample;
                d1 = first;
                d2 = second;
                d3 = third;
            }
            int selected = 0;
            long smallest = long.MaxValue;
            int count = samples.Length - MaximumOrder;
            for (int order = 0; order <= MaximumOrder; order++)
            {
                int k = EstimateParameter(sums[order], count);
                long estimate = order * precision + (samples.Length - order) * (k + 1L) + (sums[order] >> k);
                if (estimate < smallest)
                {
                    selected = order;
                    smallest = estimate;
                }
            }
            return selected;
        }

        private static FlacSubframePlan PlanPartitions(FlacSubframePlan best, ReadOnlySpan<long> residual, int order,
            int samples, int partitionOrder)
        {
            int partitions = 1 << partitionOrder;
            int partitionSize = samples >> partitionOrder;
            long bits = 8 + best.WastedBits + order * best.Precision + 6;
            uint parameters = 0;
            int parameterBits = 4;
            int offset = 0;
            for (int partition = 0; partition < partitions; partition++)
            {
                int length = partition == 0 ? partitionSize - order : partitionSize;
                int k = SelectParameter(residual.Slice(offset, length), out long encoded);
                offset += length;
                bits += encoded;
                parameters |= (uint)k << (partition * 5);
                if (k > 14) { parameterBits = 5; }
            }
            bits += partitions * parameterBits;
            return bits < best.BitCount
                ? new(Fixed + order, best.Precision, best.WastedBits, (int)bits, partitionOrder, parameterBits, parameters)
                : best;
        }

        private static int SelectParameter(ReadOnlySpan<long> residual, out long bits)
        {
            long total = 0;
            foreach (long value in residual) { total += value; }
            int middle = EstimateParameter(total, residual.Length);
            int lower = Math.Max(0, middle - 1);
            int upper = Math.Min(30, middle + 1);
            long lowBits = residual.Length * (lower + 1L);
            long midBits = residual.Length * (middle + 1L);
            long highBits = residual.Length * (upper + 1L);
            foreach (long value in residual)
            {
                lowBits += value >> lower;
                midBits += value >> middle;
                highBits += value >> upper;
            }
            if (lowBits <= midBits && lowBits <= highBits)
            {
                bits = lowBits;
                return lower;
            }
            if (highBits < midBits)
            {
                bits = highBits;
                return upper;
            }
            bits = midBits;
            return middle;
        }

        private static int EstimateParameter(long sum, int count) => Math.Clamp(BitOperations.Log2((ulong)(sum / count + 1)) - 1, 0, 30);

        private static long Fold(long value) => (value << 1) ^ (value >> 63);
    }
}
