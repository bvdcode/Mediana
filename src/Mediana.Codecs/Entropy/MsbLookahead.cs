// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Entropy
{
    internal static class MsbLookahead
    {
        // At least 25 usable high bits, zero-padded at the end of storage. The caller checks the logical bit limit.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint PeekWord(ReadOnlySpan<byte> data, int position)
        {
            int index = position >> 3;
            uint word = index <= data.Length - 4
                ? BinaryPrimitives.ReadUInt32BigEndian(data[index..])
                : (uint)(ReadTail(data[index..]) >> 32);
            return word << (position & 7);
        }

        // At least 57 usable high bits with the same padding and consumption rules as PeekWord.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong PeekDoubleWord(ReadOnlySpan<byte> data, int position)
        {
            ReadOnlySpan<byte> source = data[(position >> 3)..];
            ulong word = source.Length >= sizeof(ulong)
                ? BinaryPrimitives.ReadUInt64BigEndian(source)
                : ReadTail(source);
            return word << (position & 7);
        }

        private static ulong ReadTail(ReadOnlySpan<byte> tail)
        {
            ulong word = 0;
            for (int i = 0; i < tail.Length; i++)
            {
                word |= (ulong)tail[i] << (56 - i * 8);
            }
            return word;
        }
    }
}
