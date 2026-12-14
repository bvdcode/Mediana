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
                : ReadTail(data[index..]);
            return word << (position & 7);
        }

        private static uint ReadTail(ReadOnlySpan<byte> tail)
        {
            uint word = 0;
            for (int i = 0; i < tail.Length; i++)
            {
                word |= (uint)tail[i] << (24 - i * 8);
            }
            return word;
        }
    }
}
