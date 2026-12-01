// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal partial class H264TemporalQuantization
    {
        private static uint ReduceFour(ReadOnlySpan<byte> top, ReadOnlySpan<byte> bottom, int offset)
        {
            Vector128<ushort> pairs = (Load(top, offset).AsUInt16() >> 8) + (Load(bottom, offset).AsUInt16() >> 8);
            Vector128<uint> columns = pairs.AsUInt32();
            Vector128<uint> sum = (columns & Vector128.Create((uint)ushort.MaxValue)) + (columns >> 16);
            Vector128<ushort> averaged = Vector128.Narrow((sum + Vector128.Create(2u)) >> 2, Vector128<uint>.Zero);
            return Vector128.Narrow(averaged, Vector128<ushort>.Zero).AsUInt32().ToScalar();
        }

        private static void ClassifyFour(ReadOnlySpan<byte> samples, ReadOnlySpan<byte> prior, int offset, int stride,
            out Vector128<uint> intra, out Vector128<uint> error)
        {
            Vector128<byte> row0 = Load(samples, offset);
            Vector128<byte> row1 = Load(samples, offset + stride);
            Vector128<byte> row2 = Load(samples, offset + 2 * stride);
            Vector128<byte> row3 = Load(samples, offset + 3 * stride);
            Vector128<uint> sum = H264QuarterLuma.SumGroupsOfFour(row0) + H264QuarterLuma.SumGroupsOfFour(row1)
                + H264QuarterLuma.SumGroupsOfFour(row2) + H264QuarterLuma.SumGroupsOfFour(row3);
            Vector128<uint> mean = (sum + Vector128.Create(8u)) >> 4;
            Vector128<byte> means = Vector128.Shuffle(mean.AsByte(),
                Vector128.Create((byte)0, 0, 0, 0, 4, 4, 4, 4, 8, 8, 8, 8, 12, 12, 12, 12));
            intra = SumDifference(row0, means) + SumDifference(row1, means) + SumDifference(row2, means) + SumDifference(row3, means);
            error = SumDifference(row0, Load(prior, offset)) + SumDifference(row1, Load(prior, offset + stride))
                + SumDifference(row2, Load(prior, offset + 2 * stride)) + SumDifference(row3, Load(prior, offset + 3 * stride));
        }

        private static void ClassifyOne(ReadOnlySpan<byte> samples, ReadOnlySpan<byte> prior, int offset, int stride,
            out int intra, out int error)
        {
            int total = 0;
            error = 0;
            for (int row = 0; row < SampleBlockWidth; row++)
            {
                int start = offset + row * stride;
                for (int column = 0; column < SampleBlockWidth; column++)
                {
                    int index = start + column;
                    int value = samples[index];
                    total += value;
                    error += Math.Abs(value - prior[index]);
                }
            }
            int mean = (total + 8) >> 4;
            intra = 0;
            for (int row = 0; row < SampleBlockWidth; row++)
            {
                int start = offset + row * stride;
                for (int column = 0; column < SampleBlockWidth; column++)
                {
                    intra += Math.Abs(samples[start + column] - mean);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreClassification(Span<ushort> intraCost, Span<byte> gain, int address, int intra, int error,
            ref int active, ref int weak)
        {
            intraCost[address] = (ushort)intra;
            byte prediction = (byte)(Math.Max(0, intra - error) * PredictionScale / (16 + intra));
            gain[address] = prediction;
            if (intra >= MinimumAppearanceActivity)
            {
                active++;
                weak += prediction < WeakPrediction ? 1 : 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<uint> SumDifference(Vector128<byte> first, Vector128<byte> second) =>
            H264QuarterLuma.SumGroupsOfFour(Vector128.Max(first, second) - Vector128.Min(first, second));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<byte> Load(ReadOnlySpan<byte> data, int offset) =>
            Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(data), (nuint)offset);
    }
}
