// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal ref struct H264CavlcDirectWindow
    {
        private readonly ReadOnlySpan<byte> source;
        private int start;
        public ulong Value;
        public int Available;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public H264CavlcDirectWindow(ReadOnlySpan<byte> source, int prefix)
        {
            this.source = source;
            Value = BinaryPrimitives.ReadUInt64BigEndian(source) << prefix;
            Available = 64 - prefix;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Ensure(int width)
        {
            if (Available >= width)
            {
                return;
            }
            int position = 64 - Available;
            start += position >> 3;
            int prefix = position & 7;
            Value = BinaryPrimitives.ReadUInt64BigEndian(source[start..]) << prefix;
            Available = 64 - prefix;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Skip(int length)
        {
            Value <<= length;
            Available -= length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(int length)
        {
            int result = (int)(Value >> (64 - length));
            Skip(length);
            return result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Commit(ref H264BitReader bits, int sourceStart) =>
            bits.CommitCavlcWindow(sourceStart + start + sizeof(ulong), Value, Available);
    }
}
