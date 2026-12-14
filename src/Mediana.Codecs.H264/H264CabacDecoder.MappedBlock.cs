// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacDecoder
    {
        internal int ReadMappedBlock(ref H264BitReader bits, Span<H264CabacContext> flags, Span<H264CabacContext> ends,
            Span<H264CabacContext> levels, ReadOnlySpan<byte> significance, ReadOnlySpan<byte> final,
            scoped Span<int> coefficients, int coefficientBits)
        {
            EnsureActive();
            int currentRange = range;
            ulong currentDistance = distance;
            try
            {
                ulong positions = ReadMappedPositions(ref bits, ref currentRange, ref currentDistance, flags, ends,
                    significance, final);
                int total = BitOperations.PopCount(positions);
                int first = 1;
                int continuation = 5;
                do
                {
                    int index = BitOperations.Log2(positions);
                    positions ^= 1UL << index;
                    coefficients[index] = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance,
                        levels, ref first, ref continuation, levels.Length - 1, coefficientBits);
                }
                while (positions != 0);
                return total;
            }
            finally
            {
                range = currentRange;
                distance = currentDistance;
            }
        }
    }
}
