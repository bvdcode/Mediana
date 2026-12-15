// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Streaming.Rtp
{
    internal static class RtcpTransportChunk
    {
        private const int RunMask = 0x1fff;
        private const int OneBit = 0x8000;
        private const int TwoBits = 0xc000;
        private const int OneBitCount = 14;
        private const int TwoBitCount = 7;

        internal static int Count(int chunk) => chunk < OneBit ? chunk & RunMask :
            chunk < TwoBits ? OneBitCount : TwoBitCount;

        internal static int Symbol(int chunk, int index) => chunk < OneBit ? chunk >> 13 :
            chunk < TwoBits ? (chunk >> (13 - index)) & 1 : (chunk >> (12 - 2 * index)) & 3;

        internal static bool TryMeasure(int chunk, int remaining, out int count, out int bytes)
        {
            if (chunk < OneBit)
            {
                count = chunk & RunMask;
                int size = chunk >> 13;
                bytes = count * size;
                return size != 3 && count > 0 && count <= remaining;
            }
            if (chunk < TwoBits)
            {
                count = Math.Min(remaining, OneBitCount);
                bytes = BitOperations.PopCount((uint)(chunk & 0x3fff) >> (OneBitCount - count));
                return true;
            }
            count = Math.Min(remaining, TwoBitCount);
            uint symbols = (uint)(chunk & 0x3fff) >> (2 * (TwoBitCount - count));
            uint low = symbols & 0x1555;
            uint high = (symbols >> 1) & 0x1555;
            bytes = BitOperations.PopCount(low) + 2 * BitOperations.PopCount(high);
            return (low & high) == 0;
        }

        internal static ushort Encode(ReadOnlySpan<RtcpTransportStatus> statuses, out int count)
        {
            int first = statuses[0].Symbol;
            int limit = Math.Min(statuses.Length, RunMask);
            count = 1;
            while (count < limit && statuses[count].Symbol == first)
            {
                count++;
            }
            if (count == limit || count >= OneBitCount || (first == 2 && count >= TwoBitCount))
            {
                return (ushort)((first << 13) | count);
            }

            int bits = OneBit;
            count = Math.Min(OneBitCount, statuses.Length);
            for (int i = 0; i < count; i++)
            {
                int symbol = statuses[i].Symbol;
                if (symbol == 2)
                {
                    bits = TwoBits;
                    count = Math.Min(TwoBitCount, statuses.Length);
                    for (int j = 0; j < count; j++)
                    {
                        bits |= statuses[j].Symbol << (12 - 2 * j);
                    }
                    break;
                }
                bits |= symbol << (13 - i);
            }
            return (ushort)bits;
        }
    }
}
