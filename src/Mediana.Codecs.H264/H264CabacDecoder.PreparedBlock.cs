// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacDecoder
    {
        internal void ReadPreparedBlock(ref H264BitReader bits, Span<H264CabacContext> contexts,
            int qp, scoped Span<int> coefficients, out H264ResidualSymmetry symmetry, out int dcLevel)
        {
            EnsureActive();
            int currentRange = range;
            ulong currentDistance = distance;
            try
            {
                ulong positions = ReadPreparedPositions(ref bits, ref currentRange, ref currentDistance, contexts);
                symmetry = H264VectorInverse8x8.GetSymmetry(positions);
                int first = 1;
                int continuation = 5;
                Span<H264CabacContext> levels = contexts[24..];
                if (positions == 1)
                {
                    dcLevel = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance, levels,
                        ref first, ref continuation);
                    return;
                }

                dcLevel = 0;
                coefficients[..H264VectorInverse8x8.PreparedLength(symmetry)].Clear();
                ReadOnlySpan<int> layout = H264VectorInverse8x8.PreparedLayout(qp, symmetry);
                int shift = Math.Max(2 - qp / 6, 0);
                int rounding = (1 << shift) >> 1;
                while (positions != 0)
                {
                    int index = BitOperations.Log2(positions);
                    positions ^= 1UL << index;
                    int level = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance, levels,
                        ref first, ref continuation);
                    int entry = layout[index];
                    int indexInBlock = entry & H264VectorInverse8x8.PreparedIndexMask;
                    int scale = entry >> H264VectorInverse8x8.PreparedIndexBits;
                    coefficients[indexInBlock] = (level * scale + rounding) >> shift;
                }
            }
            finally
            {
                range = currentRange;
                distance = currentDistance;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong ReadPreparedPositions(ref H264BitReader bits, ref int range, ref ulong distance,
            Span<H264CabacContext> contexts)
        {
            ReadOnlySpan<byte> significance = H264CabacResidual.Significant8x8;
            ReadOnlySpan<byte> final = H264CabacResidual.Last8x8;
            ulong positions = 0;
            for (int index = 0; index < 63; index++)
            {
                if (!ReadActiveBin(ref bits, ref range, ref distance, ref contexts[significance[index]]))
                {
                    continue;
                }
                positions |= 1UL << index;
                if (ReadActiveBin(ref bits, ref range, ref distance, ref contexts[15 + final[index]]))
                {
                    return positions;
                }
            }
            return positions | (1UL << 63);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadPreparedLevel(ref H264BitReader bits, ref int range, ref ulong distance,
            Span<H264CabacContext> contexts, ref int first, ref int continuation, int limit = 9)
        {
            int unit = ReadSignedUnitOrMagnitude(ref bits, ref range, ref distance, ref contexts[first]);
            if (unit != 0)
            {
                if (first is > 0 and < 4)
                {
                    first++;
                }
                return unit;
            }

            ref H264CabacContext magnitudeContext = ref contexts[continuation];
            int prefix = 1;
            while (prefix < 14)
            {
                int sign = ReadSignedUnitOrMagnitude(ref bits, ref range, ref distance, ref magnitudeContext);
                if (sign != 0)
                {
                    first = 0;
                    continuation = Math.Min(limit, continuation + 1);
                    return sign * (prefix + 1);
                }
                prefix++;
            }

            int magnitude = 15 + ReadPreparedSuffix(ref bits, range, ref distance);
            first = 0;
            continuation = Math.Min(limit, continuation + 1);

            int value = BypassCore(ref bits, range, ref distance) ? -magnitude : magnitude;
            if (value is < short.MinValue or > short.MaxValue)
            {
                throw new InvalidDataException("The H.264 CABAC coefficient exceeds the declared transform precision.");
            }
            return value;
        }

        private static int ReadPreparedSuffix(ref H264BitReader bits, int range, ref ulong distance)
        {
            int order = 0;
            int value = 0;
            while (BypassCore(ref bits, range, ref distance))
            {
                if (order == 15)
                {
                    throw new InvalidDataException("The H.264 CABAC coefficient suffix exceeds the supported precision.");
                }
                value += 1 << order++;
            }

            int remainder = 0;
            for (int bit = 0; bit < order; bit++)
            {
                remainder = (remainder << 1) | (BypassCore(ref bits, range, ref distance) ? 1 : 0);
            }
            return value + remainder;
        }
    }
}
