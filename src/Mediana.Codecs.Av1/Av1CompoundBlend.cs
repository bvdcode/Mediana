// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1CompoundBlend<T>(Span<ushort> predictionStorage, Av1CompoundPrediction compound = default,
        Span<byte> maskStorage = default, int maskStride = 0, int subX = 0, int subY = 0, bool luma = true, int bitDepth = 8)
        where T : unmanaged, IBinaryInteger<T>
    {
        private readonly Span<ushort> prediction = predictionStorage;
        private readonly Span<byte> mask = maskStorage;
        private readonly Av1InterPrecision<T> precision = new(bitDepth);

        internal bool Active => !prediction.IsEmpty;
        internal bool Second => compound.Weights.Second != 0 || compound.Mask != Av1CompoundMaskType.None;

        internal T Apply(int row, int column, int width, int value)
        {
            int index = row * width + column;
            if (!Second) { prediction[index] = precision.StoreCompound(value); return T.Zero; }
            int first = precision.LoadCompound(prediction[index]);
            if (compound.Mask == Av1CompoundMaskType.None)
            {
                return Weighted(first, value, precision.PostShift + 4);
            }
            return Masked(row, column, first, value);
        }

        internal void WriteConvolvedRow(Span<T> destination, ReadOnlySpan<int> sums, int row)
        {
            Span<ushort> previous = prediction.Slice(row * sums.Length, sums.Length);
            if (!Second)
            {
                for (int column = 0; column < sums.Length; column++)
                {
                    previous[column] = precision.StoreCompound(RoundConvolution(sums[column]));
                }
                return;
            }
            if (compound.Mask == Av1CompoundMaskType.None)
            {
                int shift = precision.PostShift + 4;
                int column = WeightedVectors(destination, sums, previous, shift);
                for (; column < sums.Length; column++)
                {
                    destination[column] = Weighted(precision.LoadCompound(previous[column]), RoundConvolution(sums[column]), shift);
                }
                return;
            }
            for (int column = 0; column < sums.Length; column++)
            {
                destination[column] = Masked(row, column, precision.LoadCompound(previous[column]), RoundConvolution(sums[column]));
            }
        }

        private static int RoundConvolution(int sum) => (sum + 64) >> 7;

        private T Weighted(int first, int second, int shift)
        {
            int sum = compound.Weights.First * first + compound.Weights.Second * second;
            return T.CreateTruncating(Math.Clamp((sum + (1 << (shift - 1))) >> shift, 0, precision.Maximum));
        }

        private int WeightedVectors(Span<T> destination, ReadOnlySpan<int> sums, ReadOnlySpan<ushort> previous, int shift)
        {
            if (!Vector128.IsHardwareAccelerated || typeof(T) != typeof(byte) && typeof(T) != typeof(ushort))
            {
                return 0;
            }
            Vector128<int> offset = Vector128.Create(precision.LoadCompound(0));
            Vector128<int> maximum = Vector128.Create(precision.Maximum);
            Vector128<int> rounding = Vector128.Create(1 << (shift - 1));
            Vector128<int> filterRounding = Vector128.Create(64);
            Vector128<int> firstWeight = Vector128.Create(compound.Weights.First);
            Vector128<int> secondWeight = Vector128.Create(compound.Weights.Second);
            ref int next = ref MemoryMarshal.GetReference(sums);
            ref ushort stored = ref MemoryMarshal.GetReference(previous);
            int column = 0;
            for (; column <= sums.Length - Vector128<ushort>.Count; column += Vector128<ushort>.Count)
            {
                Vector128<ushort> pair = Vector128.LoadUnsafe(ref stored, (nuint)column);
                Vector128<int> left = typeof(T) == typeof(byte) ? Vector128.WidenLower(pair.AsInt16()) : Vector128.WidenLower(pair).AsInt32() + offset;
                Vector128<int> right = typeof(T) == typeof(byte) ? Vector128.WidenUpper(pair.AsInt16()) : Vector128.WidenUpper(pair).AsInt32() + offset;
                Vector128<int> secondLeft = (Vector128.LoadUnsafe(ref next, (nuint)column) + filterRounding) >> 7;
                Vector128<int> secondRight = (Vector128.LoadUnsafe(ref next, (nuint)(column + Vector128<int>.Count)) + filterRounding) >> 7;
                left = (left * firstWeight + secondLeft * secondWeight + rounding) >> shift;
                right = (right * firstWeight + secondRight * secondWeight + rounding) >> shift;
                left = Vector128.Min(Vector128.Max(left, Vector128<int>.Zero), maximum);
                right = Vector128.Min(Vector128.Max(right, Vector128<int>.Zero), maximum);
                Vector128<ushort> output = Vector128.Narrow(left, right).AsUInt16();
                if (typeof(T) == typeof(byte))
                {
                    ref byte bytes = ref MemoryMarshal.GetReference(MemoryMarshal.AsBytes(destination));
                    Vector128.Narrow(output, Vector128<ushort>.Zero).GetLower().StoreUnsafe(ref bytes, (nuint)column);
                }
                else
                {
                    ref ushort words = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<T, ushort>(destination));
                    output.StoreUnsafe(ref words, (nuint)column);
                }
            }
            return column;
        }

        private T Masked(int row, int column, int first, int value)
        {
            int weight;
            if (luma)
            {
                int position = row * maskStride + column;
                if (compound.Mask == Av1CompoundMaskType.Difference)
                {
                    int shift = precision.DifferenceShift;
                    int difference = (Math.Abs(first - value) + (1 << (shift - 1))) >> shift;
                    int m = Math.Min(64, 38 + difference / 16);
                    mask[position] = (byte)(compound.Sign == 0 ? m : 64 - m);
                }
                weight = mask[position];
            }
            else
            {
                weight = Av1MaskSampling.Weight(mask, maskStride, subX, subY, row, column);
            }
            int maskShift = precision.PostShift + 6;
            return T.CreateTruncating(Math.Clamp((weight * first + (64 - weight) * value + (1 << (maskShift - 1))) >> maskShift, 0, precision.Maximum));
        }
    }
}
