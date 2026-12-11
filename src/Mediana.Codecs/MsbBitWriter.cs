// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs
{
    internal ref struct MsbBitWriter(Span<byte> destination)
    {
        private readonly Span<byte> destination = destination;
        private ulong cache;
        private int pending;
        private int position;

        public bool Full { get; private set; }

        public void Write(ulong value, int count)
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

        public void WriteSigned(long value, int count) => Write(unchecked((ulong)value) & (ulong.MaxValue >> (64 - count)), count);

        public void WriteZeroes(int count)
        {
            if (pending != 0)
            {
                int head = Math.Min(count, 8 - pending);
                Write(0, head);
                count -= head;
            }
            int bytes = count >> 3;
            if (Full || bytes > destination.Length - position)
            {
                Full = true;
                return;
            }
            destination.Slice(position, bytes).Clear();
            position += bytes;
            Write(0, count & 7);
        }

        public int FinishByteAligned()
        {
            Write(0, (-pending) & 7);
            return Full ? 0 : position;
        }
    }
}
