// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Flac
{
    internal static class FlacSubframeEncoder
    {
        private const int Constant = 0;
        private const int Verbatim = 1;
        private const int Fixed = 8;
        internal const int Linear = 32;
        private const int MaximumOrder = 4;
        private const int MaximumPartitionOrder = 2;

        public static FlacSubframePlan Plan(ReadOnlySpan<long> samples, int depth, Span<long> scratch,
            Span<int> coefficients, Span<long> linearResiduals, CancellationToken token)
        {
            (long variation, long used) = InspectSamples(samples);
            if (variation == 0) { return new(Constant, depth, 0, 8 + depth); }

            int wasted = Math.Min(BitOperations.TrailingZeroCount((ulong)used), depth - 1);
            int precision = depth - wasted;
            FlacSubframePlan best = new(Verbatim, precision, wasted, 8 + wasted + samples.Length * precision);
            int order = ChooseOrder(samples, wasted, precision);
            best = PlanPredictor(samples, scratch, best, new(Fixed + order, precision, wasted, 0), [], [], token);
            if (coefficients.IsEmpty) { return best; }

            int linearOrder = FlacLinearPredictor.Fit(samples, wasted, precision, scratch, linearResiduals, coefficients, out int shift, token);
            return linearOrder == 0 ? best : PlanPredictor(samples, linearResiduals, best,
                new(Linear - 1 + linearOrder, precision, wasted, 0, PredictionShift: shift),
                coefficients[..linearOrder], MemoryMarshal.Cast<long, double>(scratch), token);
        }

        private static FlacSubframePlan PlanPredictor(ReadOnlySpan<long> samples, Span<long> scratch,
            FlacSubframePlan best, FlacSubframePlan candidate, ReadOnlySpan<int> coefficients, ReadOnlySpan<double> signal,
            CancellationToken token)
        {
            int order = GetPredictorOrder(candidate.Type);
            Span<long> residual = scratch[..(samples.Length - order)];
            int partitionCount = 1 << MaximumPartitionOrder;
            int partitionOrder = samples.Length % partitionCount == 0 && samples.Length / partitionCount > order ? MaximumPartitionOrder : 0;
            int partitions = 1 << partitionOrder;
            int partSize = samples.Length >> partitionOrder;
            Span<long> sums = stackalloc long[partitions];
            long total = 0;
            for (int partition = 0; partition < partitions; partition++)
            {
                int start = partition == 0 ? order : partition * partSize;
                int end = (partition + 1) * partSize;
                Span<long> part = residual.Slice(start - order, end - start);
                long sum = coefficients.IsEmpty
                    ? StoreFixedResiduals(samples, start, order, candidate, part, token)
                    : FlacLinearPredictor.StoreResiduals(signal, start, coefficients, candidate.PredictionShift, part, token);
                if (sum < 0) { return best; }

                sums[partition] = sum;
                total += sum;
            }
            best = PlanPartitions(best, candidate, residual, order, samples.Length, 0, [total]);
            if (partitionOrder != 0)
            {
                best = PlanPartitions(best, candidate, residual, order, samples.Length, partitionOrder, sums);
            }
            return best;
        }

        public static void Write(ref MsbBitWriter bits, scoped ReadOnlySpan<long> samples, FlacSubframePlan plan,
            scoped ReadOnlySpan<int> coefficients, scoped ReadOnlySpan<long> linearResiduals, CancellationToken token)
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
            int warmup = plan.Type == Verbatim ? samples.Length : GetPredictorOrder(plan.Type);
            for (int i = 0; i < warmup; i++)
            {
                if ((i & 255) == 0) { token.ThrowIfCancellationRequested(); }
                bits.WriteSigned(samples[i] >> plan.WastedBits, plan.Precision);
            }
            if (plan.Type == Verbatim) { return; }

            coefficients = plan.Type >= Linear ? coefficients[..warmup] : [];
            if (!coefficients.IsEmpty)
            {
                bits.Write(FlacLinearPredictor.CoefficientBits - 1, 4);
                bits.Write((uint)plan.PredictionShift, 5);
                foreach (int coefficient in coefficients)
                {
                    bits.WriteSigned(coefficient, FlacLinearPredictor.CoefficientBits);
                }
            }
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
                    ulong value = coefficients.IsEmpty
                        ? (ulong)Fold((samples[i] >> plan.WastedBits) - FlacFixedPredictor.Predict(samples, i, warmup, plan.WastedBits))
                        : (ulong)linearResiduals[i - warmup];
                    int zeros = checked((int)(value >> k));
                    ulong code = (mask + 1) | (value & mask);
                    int width = zeros + k + 1;
                    if (width <= 56)
                    {
                        bits.Write(code, width);
                    }
                    else
                    {
                        bits.WriteZeroes(zeros);
                        bits.Write(code, k + 1);
                    }
                }
            }
        }

        private static (long Variation, long Used) InspectSamples(ReadOnlySpan<long> samples)
        {
            long first = samples[0];
            long variation = 0;
            long used = 0;
            int offset = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                Vector128<long> opening = Vector128.Create(first);
                Vector128<long> changed = Vector128<long>.Zero;
                Vector128<long> present = Vector128<long>.Zero;
                ref readonly long source = ref MemoryMarshal.GetReference(samples);
                for (; offset <= samples.Length - Vector128<long>.Count; offset += Vector128<long>.Count)
                {
                    Vector128<long> block = Vector128.LoadUnsafe(in source, (nuint)offset);
                    changed |= opening ^ block;
                    present |= block;
                }
                variation = changed.ToScalar() | changed.GetElement(1);
                used = present.ToScalar() | present.GetElement(1);
            }
            foreach (long sample in samples[offset..])
            {
                variation |= first ^ sample;
                used |= sample;
            }
            return (variation, used);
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

        private static FlacSubframePlan PlanPartitions(FlacSubframePlan best, FlacSubframePlan candidate, ReadOnlySpan<long> residual, int order,
            int samples, int partitionOrder, ReadOnlySpan<long> sums)
        {
            int partitions = 1 << partitionOrder;
            int partitionSize = samples >> partitionOrder;
            long bits = 8 + candidate.WastedBits + order * candidate.Precision + 6;
            if (candidate.Type >= Linear) { bits += 9 + order * FlacLinearPredictor.CoefficientBits; }
            uint parameters = 0;
            int parameterBits = 4;
            int offset = 0;
            for (int partition = 0; partition < partitions; partition++)
            {
                int length = partition == 0 ? partitionSize - order : partitionSize;
                int k = SelectParameter(residual.Slice(offset, length), sums[partition], out long encoded);
                offset += length;
                bits += encoded;
                parameters |= (uint)k << (partition * 5);
                if (k > 14) { parameterBits = 5; }
            }
            bits += partitions * parameterBits;
            return bits < best.BitCount
                ? candidate with { BitCount = (int)bits, PartitionOrder = partitionOrder, ParameterBits = parameterBits, RiceParameters = parameters }
                : best;
        }

        private static int GetPredictorOrder(int type) => type >= Linear ? type - (Linear - 1) : type - Fixed;

        private static long StoreFixedResiduals(ReadOnlySpan<long> samples, int start, int order, FlacSubframePlan plan,
            Span<long> residuals, CancellationToken token)
        {
            int wasted = plan.WastedBits;
            bool checkRange = plan.Precision + order >= 32;
            long total = 0;
            for (int offset = 0; offset < residuals.Length; offset++)
            {
                if ((offset & 255) == 0) { token.ThrowIfCancellationRequested(); }
                int index = start + offset;
                long value = Fold((samples[index] >> wasted) - FlacFixedPredictor.Predict(samples, index, order, wasted));
                if (checkRange && value >= uint.MaxValue) { return -1; }

                residuals[offset] = value;
                total += value;
            }
            return total;
        }

        private static int SelectParameter(ReadOnlySpan<long> residual, long total, out long bits)
        {
            int middle = EstimateParameter(total, residual.Length);
            int lower = Math.Max(0, middle - 1);
            int upper = Math.Min(30, middle + 1);
            long lowBits = residual.Length * (lower + 1L);
            long midBits = residual.Length * (middle + 1L);
            long highBits = residual.Length * (upper + 1L);
            int offset = 0;
            if (Vector.IsHardwareAccelerated)
            {
                Vector<long> low = Vector<long>.Zero;
                Vector<long> mid = Vector<long>.Zero;
                Vector<long> high = Vector<long>.Zero;
                ref readonly long source = ref MemoryMarshal.GetReference(residual);
                int lanes = Vector<long>.Count;
                for (; offset <= residual.Length - lanes; offset += lanes)
                {
                    Vector<long> values = Vector.LoadUnsafe(in source, (nuint)offset);
                    low += Vector.ShiftRightLogical(values, lower);
                    mid += Vector.ShiftRightLogical(values, middle);
                    high += Vector.ShiftRightLogical(values, upper);
                }
                lowBits += Vector.Sum(low);
                midBits += Vector.Sum(mid);
                highBits += Vector.Sum(high);
            }
            foreach (long value in residual[offset..])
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
