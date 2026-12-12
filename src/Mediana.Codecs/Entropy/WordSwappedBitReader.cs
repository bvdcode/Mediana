// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Entropy
{
    internal ref struct WordSwappedBitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> bytes = data;
        private ulong window;
        private int available;
        private int offset;

        internal readonly int BytesRemaining => bytes.Length - offset;
        internal readonly int BufferedBits => available;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint Read(int width)
        {
            uint value = Peek(width);
            Skip(width);
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint Peek(int width)
        {
            if (available < width && offset <= bytes.Length - sizeof(uint))
            {
                ulong word = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
                window |= word << (32 - available);
                available += 32;
                offset += sizeof(uint);
            }
            return (uint)(window >> (64 - width));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Skip(int width)
        {
            if (available < width)
            {
                throw new InvalidDataException("The bitstream ends in a codeword.");
            }
            available -= width;
            window <<= width;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int ReadBit()
        {
            int value = (int)Peek(1);
            Skip(1);
            return value;
        }
    }
}
