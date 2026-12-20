// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs.Entropy;

namespace Mediana.Codecs.Aac
{
    internal ref struct AacBitReader
    {
        private readonly ReadOnlySpan<byte> data;
        private readonly int end;
        private int position;

        public AacBitReader(ReadOnlySpan<byte> data)
        {
            if (data.Length > int.MaxValue / 8)
            {
                throw new ArgumentOutOfRangeException(nameof(data));
            }
            this.data = data;
            end = data.Length * 8;
        }

        private AacBitReader(ReadOnlySpan<byte> data, int position, int end)
        {
            this.data = data;
            this.position = position;
            this.end = end;
        }

        public readonly int Remaining => end - position;
        public readonly int Position => position;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly uint PeekWord() => MsbLookahead.PeekWord(data, position);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ulong PeekWindow() => MsbLookahead.PeekDoubleWord(data, position);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 24);
            if (count > Remaining)
            {
                ThrowTruncated();
            }
            if (count == 0)
            {
                return 0;
            }
            int result = (int)(PeekWord() >> (32 - count));
            position += count;
            return result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Skip(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (count > Remaining)
            {
                ThrowTruncated();
            }
            position += count;
        }

        private static void ThrowTruncated() => throw new InvalidDataException("The AAC access unit is truncated.");

        public void Align() => Skip((8 - (position & 7)) & 7);

        public AacBitReader ReadSubstream(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (count > Remaining)
            {
                ThrowTruncated();
            }
            AacBitReader result = new(data, position, position + count);
            position += count;
            return result;
        }
    }
}
