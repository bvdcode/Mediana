// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacDecoder
    {
        internal int ReadLinearBlock(ref H264BitReader bits, Span<H264CabacContext> contexts, int coded,
            int significant, int last, int level, int continuationLimit, scoped Span<int> coefficients, int coefficientBits)
        {
            EnsureActive();
            int currentRange = range;
            ulong currentDistance = distance;
            try
            {
                if (!ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref contexts[coded]))
                {
                    coefficients.Clear();
                    return 0;
                }

                coefficients.Clear();
                int scanned = coefficients.Length - 1;
                ref H264CabacContext flags = ref MemoryMarshal.GetReference(contexts.Slice(significant, scanned));
                ref H264CabacContext end = ref MemoryMarshal.GetReference(contexts.Slice(last, scanned));
                uint positions = 0;
                // The last-coded position occupies the lowest set bit so reverse scan clears it in one step.
                int index;
                for (index = 0; index < scanned; index++)
                {
                    if (!ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref Unsafe.Add(ref flags, index)))
                    {
                        continue;
                    }

                    positions |= 0x80000000u >> index;
                    if (ReadActiveBin(ref bits, ref currentRange, ref currentDistance, ref Unsafe.Add(ref end, index)))
                    {
                        break;
                    }
                }

                positions |= 0x80000000u >> index;
                int total = BitOperations.PopCount(positions);
                int first = 1;
                int continuation = 5;
                Span<H264CabacContext> levels = contexts.Slice(level, continuationLimit + 6);
                do
                {
                    index = 31 - BitOperations.TrailingZeroCount(positions);
                    positions &= positions - 1;
                    coefficients[index] = ReadPreparedLevel(ref bits, ref currentRange, ref currentDistance,
                        levels, ref first, ref continuation, continuationLimit + 5, coefficientBits);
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
