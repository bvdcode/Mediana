// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.HuffYuv
{
    internal ref struct HuffYuvBitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> bytes = data;
        private ulong window;
        private int available;
        private int offset;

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
                throw new InvalidDataException("The HuffYUV packet ends in a codeword.");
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
