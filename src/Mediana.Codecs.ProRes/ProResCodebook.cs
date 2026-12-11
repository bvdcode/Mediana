// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.ProRes
{
    internal readonly record struct ProResCodebook(int LastRiceQuotient, int RiceOrder, int ExpOrder)
    {
        internal static ProResCodebook FirstDc => new(-1, 0, 5);

        internal static ProResCodebook Dc(int previousMagnitude) => previousMagnitude switch
        {
            0 => new(-1, 0, 0),
            1 => new(-1, 0, 1),
            2 => new(1, 2, 3),
            _ => new(-1, 0, 3)
        };

        internal static ProResCodebook Run(int previous) => previous switch
        {
            <= 1 => new(2, 0, 1),
            <= 3 => new(1, 0, 1),
            4 => new(-1, 0, 0),
            <= 8 => new(1, 1, 2),
            <= 14 => new(-1, 0, 1),
            _ => new(-1, 0, 2)
        };

        internal static ProResCodebook Level(int previous) => previous switch
        {
            0 => new(2, 0, 2),
            1 => new(1, 0, 1),
            2 => new(2, 0, 1),
            3 => new(-1, 0, 0),
            <= 7 => new(-1, 0, 1),
            _ => new(-1, 0, 2)
        };

        internal void Write(ref MsbBitWriter writer, int symbol)
        {
            int riceLimit = (LastRiceQuotient + 1) << RiceOrder;
            if (symbol < riceLimit)
            {
                uint stop = 1u << RiceOrder;
                writer.Write(stop | (uint)symbol & (stop - 1), (symbol >> RiceOrder) + 1 + RiceOrder);
                return;
            }
            uint biased = (uint)(symbol - riceLimit + (1 << ExpOrder));
            int suffixBits = BitOperations.Log2(biased);
            writer.Write(biased, LastRiceQuotient + 2 + 2 * suffixBits - ExpOrder);
        }
    }
}
