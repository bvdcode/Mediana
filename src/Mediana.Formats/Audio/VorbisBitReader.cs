// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Formats.Audio
{
    internal ref struct VorbisBitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> bytes = data;
        private long position;
        public readonly long Remaining => (long)bytes.Length * 8 - position;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly bool TryPeek(int count, out uint value)
        {
            int start = (int)(position >> 3);
            if (count is > 0 and <= 32 && bytes.Length - start >= sizeof(ulong))
            {
                ulong packed = BinaryPrimitives.ReadUInt64LittleEndian(bytes[start..]);
                value = (uint)(packed >> (int)(position & 7)) & (uint.MaxValue >> (32 - count));
                return true;
            }
            return TryPeekTail(start, count, out value);
        }

        private readonly bool TryPeekTail(int start, int count, out uint value)
        {
            if (count is < 0 or > 32)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            value = 0;
            if (count > Remaining || count == 0)
            {
                return count == 0;
            }
            int shift = (int)(position & 7);
            int needed = (shift + count + 7) / 8;
            ulong packed = 0;
            for (int index = 0; index < needed; index++)
            {
                packed |= (ulong)bytes[start + index] << (8 * index);
            }
            value = (uint)(packed >> shift) & (uint.MaxValue >> (32 - count));
            return true;
        }

        public uint Read(int count)
        {
            if (!TryPeek(count, out uint value)) { throw new InvalidDataException("The Vorbis bitstream is truncated."); }
            position += count;
            return value;
        }

        public bool TryRead(int count, out uint value)
        {
            if (!TryPeek(count, out value)) { position = (long)bytes.Length * 8; return false; }
            position += count;
            return true;
        }

        public void Skip(long count)
        {
            if (count < 0 || count > Remaining) { throw new InvalidDataException("The Vorbis bitstream is truncated."); }
            position += count;
        }

        public static int ILog(uint value) => 32 - System.Numerics.BitOperations.LeadingZeroCount(value);
    }
}
