// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal struct SrtpPacketIndex
    {
        private const int WindowBits = 64;
        private ulong received;
        private long highest;

        internal readonly long Estimate(ushort sequence, uint initialRollover)
        {
            if (received == 0)
            {
                return ((long)initialRollover << 16) | sequence;
            }
            int delta = sequence - (ushort)highest;
            if (delta < -32768)
            {
                delta += 65536;
            }
            else if (delta > 32768)
            {
                delta -= 65536;
            }
            return highest + delta;
        }

        internal readonly bool CanAccept(long index)
        {
            if ((ulong)index >= (1UL << 48))
            {
                return false;
            }
            long distance = highest - index;
            return received == 0 || distance < 0 || (distance < WindowBits && (received & (1UL << (int)distance)) == 0);
        }

        internal void Record(long index)
        {
            long advance = index - highest;
            if (advance > 0)
            {
                received = advance < WindowBits ? received << (int)advance : 0;
                highest = index;
            }
            received |= 1UL << (int)(highest - index);
        }
    }
}
