// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Jpeg
{
    internal ref struct JpegEntropyReader(ReadOnlySpan<byte> bytes, int position)
    {
        private readonly ReadOnlySpan<byte> bytes = bytes;
        private ulong buffer;
        private int remaining;
        internal readonly ulong Buffer => buffer;
        internal readonly int Remaining => remaining;
        internal int Position { get; private set; } = position;

        // Unavailable bits are zero only for lookup. Consume verifies the actual code length.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int PeekPrefix(int count)
        {
            if (remaining < count) { Refill(count); }
            return (int)(buffer >> (64 - count));
        }

        private void Refill(int count)
        {
            // Requests are at most 16 bits. Six more bytes fit even with 15 pending bits.
            // A byte equal to FF needs individual handling for stuffing and scan markers.
            if (bytes.Length - Position >= 8)
            {
                ulong word = BinaryPrimitives.ReadUInt64BigEndian(bytes[Position..]) >> 16;
                ulong inverted = ~word;
                if ((unchecked(inverted - 0x0101010101010101UL) & word & 0x8080808080808080UL) == 0)
                {
                    buffer |= word << (16 - remaining);
                    Position += 6;
                    remaining += 48;
                    return;
                }
            }
            while (remaining < count && Position < bytes.Length)
            {
                byte value = bytes[Position];
                if (value == 255)
                {
                    if (Position + 1 >= bytes.Length || bytes[Position + 1] != 0) { return; }
                    Position++;
                }
                Position++;
                buffer |= (ulong)value << (56 - remaining);
                remaining += 8;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Consume(int count)
        {
            if (count > remaining)
            {
                throw new InvalidDataException("JPEG entropy data ends before all scan blocks are decoded.");
            }
            remaining -= count;
            buffer <<= count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int ReadBits(int count)
        {
            if (count == 0) { return 0; }
            int value = PeekPrefix(count);
            Consume(count);
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Receive(int count)
        {
            if (count == 0) { return 0; }
            int value = ReadBits(count);
            return value < (1 << (count - 1)) ? value - ((1 << count) - 1) : value;
        }

        internal void Align()
        {
            if (remaining >= 8 || buffer != ~(ulong.MaxValue >> remaining))
            {
                throw new InvalidDataException("JPEG entropy padding must contain only one bits.");
            }
            buffer = 0;
            remaining = 0;
        }
    }
}
