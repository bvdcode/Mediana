// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal ref struct RtpBitReader(ReadOnlySpan<byte> data, int bits)
    {
        private readonly ReadOnlySpan<byte> source = data;

        public int Position { get; private set; }
        public readonly int Remaining => bits - Position;

        public int Read(int count)
        {
            if (count is < 0 or > 32 || count > Remaining)
            {
                throw new InvalidDataException("The RTP payload bit field is truncated.");
            }
            uint value = 0;
            while (count > 0)
            {
                int available = 8 - (Position & 7);
                int take = Math.Min(count, available);
                value = (value << take) | (uint)((source[Position >> 3] >> (available - take)) & ((1 << take) - 1));
                Position += take;
                count -= take;
            }
            return unchecked((int)value);
        }

        public int ReadSigned(int count)
        {
            int value = Read(count);
            return value << (32 - count) >> (32 - count);
        }

        public void Skip(int count)
        {
            if (count < 0 || count > Remaining)
            {
                throw new InvalidDataException("The RTP payload bit field is truncated.");
            }
            Position += count;
        }
    }
}
