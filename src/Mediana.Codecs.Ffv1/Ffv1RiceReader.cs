// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Ffv1
{
    internal ref struct Ffv1RiceReader(ReadOnlySpan<byte> data)
    {
        private const int MaximumReadWidth = 24;
        private const int EscapePrefix = 12;
        private readonly ReadOnlySpan<byte> bytes = data;
        private readonly long length = (long)data.Length * 8;
        private long position;

        internal bool ReadBit()
        {
            if (position >= length)
            {
                throw CreateTruncatedPayloadException();
            }
            long bitPosition = position++;
            return ((bytes[(int)(bitPosition >> 3)] << (int)(bitPosition & 7)) & 128) != 0;
        }

        internal int Read(int width)
        {
            if ((uint)width > MaximumReadWidth || width > length - position)
            {
                throw CreateTruncatedPayloadException();
            }
            if (width == 0)
            {
                return 0;
            }
            int value = (int)(PeekWord() >> (64 - width));
            position += width;
            return value;
        }

        internal int ReadSigned(int k)
        {
            ulong word = PeekWord();
            int prefix = Math.Min(EscapePrefix, BitOperations.LeadingZeroCount(word));
            bool escaped = prefix == EscapePrefix;
            int suffixWidth = escaped ? 8 : k;
            int width = (escaped ? prefix : prefix + 1) + suffixWidth;
            if ((uint)suffixWidth > MaximumReadWidth || width > length - position)
            {
                throw CreateTruncatedPayloadException();
            }
            int suffix = (int)((word >> (64 - width)) & ((1UL << suffixWidth) - 1));
            position += width;
            int mapped = escaped ? EscapePrefix - 1 + suffix : (prefix << k) + suffix;
            return (mapped & 1) == 0 ? mapped >> 1 : -1 - (mapped >> 1);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly ulong PeekWord()
        {
            int offset = (int)(position >> 3);
            ReadOnlySpan<byte> available = bytes[offset..];
            ulong word = available.Length >= sizeof(ulong) ? BinaryPrimitives.ReadUInt64BigEndian(available) : ReadTail(available);
            return word << (int)(position & 7);
        }

        private static ulong ReadTail(ReadOnlySpan<byte> bytes)
        {
            ulong word = 0;
            int shift = 56;
            foreach (byte value in bytes)
            {
                word |= (ulong)value << shift;
                shift -= 8;
            }
            return word;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static InvalidDataException CreateTruncatedPayloadException() =>
            new("The FFV1 Golomb-Rice payload is truncated or has an invalid integer width.");
    }
}
