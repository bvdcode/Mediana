// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Ffv1
{
    internal ref struct Ffv1RangeWriter
    {
        private readonly MediaBufferBuilder output;
        private readonly int initialCapacity;
        private Span<byte> destination;
        private int written;
        private int low;
        private int range = 0xFF00;
        private int pendingByte = -1;
        private int pendingCarry;

        internal Ffv1RangeWriter(MediaBufferBuilder output, int initialCapacity)
        {
            this.output = output;
            this.initialCapacity = initialCapacity;
            destination = output.GetAppendSpan(1, initialCapacity);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteBit(scoped ref byte state, bool bit)
        {
            int upper = range * state >> 8;
            range -= upper;
            if (bit)
            {
                low += range;
                range = upper;
                state = (byte)Ffv1RangeReader.DefaultTransition(state);
            }
            else
            {
                state = unchecked((byte)(256 - Ffv1RangeReader.DefaultTransition(256 - state)));
            }
            if (range < 256)
            {
                MoveWholeByte();
                range <<= 8;
            }
        }

        internal void WriteSymbol(scoped Span<byte> states, int value, bool signed = false)
        {
            WriteBit(ref states[0], value == 0);
            if (value == 0)
            {
                return;
            }

            int magnitude = Math.Abs(value);
            int exponent = BitOperations.Log2((uint)magnitude);
            for (int power = 0; power < exponent; power++)
            {
                WriteBit(ref states[1 + Math.Min(9, power)], true);
            }
            WriteBit(ref states[1 + Math.Min(9, exponent)], false);
            for (int power = exponent - 1; power >= 0; power--)
            {
                WriteBit(ref states[22 + Math.Min(9, power)], (magnitude & (1 << power)) != 0);
            }
            if (signed)
            {
                WriteBit(ref states[11 + Math.Min(10, exponent)], value < 0);
            }
        }

        internal void Finish(bool sentinel)
        {
            if (sentinel)
            {
                byte state = 129;
                WriteBit(ref state, false);
            }
            low += 255;
            MoveWholeByte();
            MoveWholeByte();
            output.Advance(written);
        }

        private void MoveWholeByte()
        {
            int high = low >> 8;
            if (pendingByte < 0)
            {
                pendingByte = high;
            }
            else if (low is <= 0xFF00 or >= 0x10000)
            {
                int carry = high >> 8;
                Emit((byte)(pendingByte + carry));
                byte fill = unchecked((byte)(carry - 1));
                while (pendingCarry != 0)
                {
                    Emit(fill);
                    pendingCarry--;
                }
                pendingByte = high & 255;
            }
            else
            {
                pendingCarry++;
            }
            low = (low & 255) << 8;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Emit(byte value)
        {
            if (written == destination.Length)
            {
                output.Advance(written);
                destination = output.GetAppendSpan(1, initialCapacity);
                written = 0;
            }
            destination[written++] = value;
        }
    }
}
