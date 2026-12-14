// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Mp3
{
    internal ref struct Mp3BitReader
    {
        private readonly ReadOnlySpan<byte> data;
        private readonly int end;

        public Mp3BitReader(ReadOnlySpan<byte> data, int start, int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            if ((long)start + length > (long)data.Length * 8 || length > int.MaxValue - start)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }
            this.data = data;
            Position = start;
            end = start + length;
        }

        public int Position { get; private set; }
        public readonly int Remaining => end - Position;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly uint PeekWord() => MsbLookahead.PeekWord(data, Position);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 24);
            if (count > Remaining)
            {
                throw new InvalidDataException("The MP3 bit field exceeds its declared data boundary.");
            }
            if (count == 0)
            {
                return 0;
            }
            int value = (int)(PeekWord() >> (32 - count));
            Position += count;
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Skip(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (count > Remaining)
            {
                throw new InvalidDataException("The MP3 bit field exceeds its declared data boundary.");
            }
            Position += count;
        }
    }
}
