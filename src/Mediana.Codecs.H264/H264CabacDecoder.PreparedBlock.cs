// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacDecoder
    {
        internal void ReadPreparedBlock(ref H264BitReader bits, Span<H264CabacContext> contexts,
            Span<H264CabacContext> levels, int qp, scoped Span<int> coefficients,
            out H264ResidualSymmetry symmetry, out int dcLevel, bool field, int bitDepth)
        {
            EnsureActive();
            int currentRange = range;
            ulong currentDistance = distance;
            try
            {
                ulong positions = ReadMappedPositions(ref bits, ref currentRange, ref currentDistance, contexts, contexts[15..],
                    field ? H264CabacResidual.Significant8x8Field : H264CabacResidual.Significant8x8, H264CabacResidual.Last8x8);
                symmetry = bitDepth == 8 ? H264VectorInverse8x8.GetSymmetry(positions, field) : H264ResidualSymmetry.None;
                int first = 1;
                int continuation = 5;
                if (positions == 1)
                {
                    dcLevel = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance, levels,
                        ref first, ref continuation, coefficientBits: bitDepth + 7);
                    return;
                }

                dcLevel = 0;
                coefficients[..H264VectorInverse8x8.PreparedLength(symmetry)].Clear();
                ReadOnlySpan<ushort> layout = H264VectorInverse8x8.PreparedLayout(qp, symmetry, field);
                int shift = Math.Max(2 - qp / 6, 0);
                int rounding = (1 << shift) >> 1;
                while (positions != 0)
                {
                    int index = BitOperations.Log2(positions);
                    positions ^= 1UL << index;
                    int level = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance, levels,
                        ref first, ref continuation, coefficientBits: bitDepth + 7);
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
        private static ulong ReadMappedPositions(ref H264BitReader bits, ref int range, ref ulong distance,
            Span<H264CabacContext> flags, Span<H264CabacContext> ends,
            ReadOnlySpan<byte> significance, ReadOnlySpan<byte> final)
        {
            ulong positions = 0;
            for (int index = 0; index < significance.Length; index++)
            {
                if (!ReadActiveBin(ref bits, ref range, ref distance, ref flags[significance[index]]))
                {
                    continue;
                }
                positions |= 1UL << index;
                if (ReadActiveBin(ref bits, ref range, ref distance, ref ends[final[index]]))
                {
                    return positions;
                }
            }
            return positions | (1UL << significance.Length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadPreparedLevel(ref H264BitReader bits, ref int range, ref ulong distance,
            Span<H264CabacContext> contexts, ref int first, ref int continuation, int limit = 9, int coefficientBits = 15)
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

            int magnitude = 15 + ReadPreparedSuffix(ref bits, range, ref distance, coefficientBits);
            first = 0;
            continuation = Math.Min(limit, continuation + 1);

            int value = BypassCore(ref bits, range, ref distance) ? -magnitude : magnitude;
            int bound = 1 << coefficientBits;
            if (value < -bound || value >= bound)
            {
                throw new InvalidDataException("The H.264 CABAC coefficient exceeds the declared transform precision.");
            }
            return value;
        }

        private static int ReadPreparedSuffix(ref H264BitReader bits, int range, ref ulong distance, int coefficientBits)
        {
            int order = 0;
            int value = 0;
            while (BypassCore(ref bits, range, ref distance))
            {
                if (order == coefficientBits)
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
