// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Entropy
{
    /// <summary>A checked MSB-first bit reader with zero-padded lookahead and explicit consumption.</summary>
    internal ref struct MsbBitReader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> unread = data;
        private ulong window;
        private int available;

        internal readonly long RemainingBits => (long)unread.Length * 8 + available;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Read(int width)
        {
            if (width == 0)
            {
                return 0;
            }
            int value = Peek(width);
            Skip(width);
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Peek(int width)
        {
            if (available < width)
            {
                if (unread.Length >= sizeof(uint))
                {
                    window |= (ulong)BinaryPrimitives.ReadUInt32BigEndian(unread) << (32 - available);
                    unread = unread[sizeof(uint)..];
                    available += 32;
                }
                else
                {
                    RefillTail();
                }
            }
            return (int)(window >> (64 - width));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Skip(int width)
        {
            if (width > available)
            {
                throw new InvalidDataException("The MSB-first bitstream is truncated.");
            }
            window <<= width;
            available -= width;
        }

        private void RefillTail()
        {
            foreach (byte value in unread)
            {
                window |= (ulong)value << (56 - available);
                available += 8;
            }
            unread = [];
        }
    }
}
