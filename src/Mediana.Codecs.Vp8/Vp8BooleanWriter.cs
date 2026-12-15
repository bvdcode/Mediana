// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8BooleanWriter(Vp8PartitionBuffer destination)
    {
        private uint range = 255;
        private uint lower;
        private int remaining = 24;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Write(bool value, int probability = 128)
        {
            uint split = 1 + (((range - 1) * (uint)probability) >> 8);
            if (value) { lower += split; range -= split; }
            else { range = split; }
            int shift = BitOperations.LeadingZeroCount(range) - 24;
            range <<= shift;
            if (shift >= remaining)
            {
                FlushByte(ref shift);
            }
            lower <<= shift;
            remaining -= shift;
        }

        private void FlushByte(ref int shift)
        {
            if ((lower >> (32 - remaining)) != 0)
            {
                Carry();
            }
            lower <<= remaining;
            destination.Add((byte)(lower >> 24));
            lower &= 0x00ffffff;
            shift -= remaining;
            remaining = 8;
        }

        internal void Literal(int value, int bits)
        {
            for (int bit = bits - 1; bit >= 0; bit--) { Write(((value >> bit) & 1) != 0); }
        }

        internal void Finish()
        {
            ulong final = (ulong)lower << remaining;
            if (final >> 32 != 0) { Carry(); }
            destination.Add((byte)(final >> 24));
            destination.Add((byte)(final >> 16));
            destination.Add((byte)(final >> 8));
            destination.Add((byte)final);
        }

        private void Carry()
        {
            int index = destination.Length - 1;
            while (index >= 0 && destination[index] == 255) { destination[index--] = 0; }
            if (index < 0) { throw new InvalidOperationException("VP8 arithmetic carry exceeds the partition."); }
            destination[index]++;
        }
    }
}
