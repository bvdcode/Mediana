// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Containers.Mp4
{
    internal static class Mp4CompositionOrder
    {
        // Prove that CTTS just permutes a constant-rate sequence. Bit zero is the next
        // missing presentation slot. Wider or irregular permutations use the full index.
        public static bool PreservesDurations(Mp4Table composition, bool signed, uint duration, CancellationToken token)
        {
            if (duration == 0 || composition.Count == 0)
            {
                return false;
            }
            long origin = Offset(0);
            ulong pending = 0;
            for (int index = 0; index < composition.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                long delta = Offset(index) - origin;
                if (pending == 0 && delta == 0)
                {
                    continue;
                }
                (long displacement, long remainder) = Math.DivRem(delta, duration);
                long start = BitOperations.PopCount(pending) + displacement;
                uint count = composition.UInt32(index);
                if (remainder != 0 || start < 0 || start + count > sizeof(ulong) * 8 || count >= sizeof(ulong) * 8)
                {
                    return false;
                }
                ulong run = ((1UL << (int)count) - 1) << (int)start;
                if ((pending & run) != 0)
                {
                    return false;
                }
                pending |= run;
                pending = pending == ulong.MaxValue ? 0 : pending >> BitOperations.TrailingZeroCount(~pending);
            }
            return pending == 0;

            long Offset(int index) => signed ? composition.Int32(index, 4) : composition.UInt32(index, 4);
        }
    }
}
