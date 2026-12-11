// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Alac
{
    internal ref struct AlacBitWriter(Span<byte> destination)
    {
        private readonly Span<byte> destination = destination;
        private ulong cache;
        private int pending;
        private int position;

        public bool Full { get; private set; }

        public void Write(uint value, int count)
        {
            int bits = pending + count;
            if (Full || (bits >> 3) > destination.Length - position)
            {
                Full = true;
                return;
            }
            cache = (cache << count) | value;
            while (bits >= 8)
            {
                bits -= 8;
                destination[position++] = (byte)(cache >> bits);
            }
            pending = bits;
        }

        public void WriteSigned(int value, int count) => Write(unchecked((uint)value) & (uint.MaxValue >> (32 - count)), count);

        public int Finish()
        {
            Write(7, 3);
            Write(0, (-pending) & 7);
            return Full ? 0 : position;
        }
    }
}
