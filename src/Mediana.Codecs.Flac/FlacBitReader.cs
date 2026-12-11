// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;

namespace Mediana.Codecs.Flac
{
    internal ref struct FlacBitReader(ReadOnlySpan<byte> data, int position)
    {
        private readonly ReadOnlySpan<byte> bytes = data;

        public int Position { get; private set; } = position;

        public bool TryRead(int count, out ulong value)
        {
            if (count == 0)
            {
                value = 0;
                return true;
            }
            int skip = Position & 7;
            if (count <= 64 - skip && TryPeekWord(out ulong word))
            {
                value = (word << skip) >> (64 - count);
                Position += count;
                return true;
            }
            return TryReadAcrossBytes(count, out value);
        }

        public bool TryReadRice(int parameter, out ulong folded)
        {
            folded = 0;
            if (!TryPeekWord(out ulong word))
            {
                return false;
            }
            int skip = Position & 7;
            word <<= skip;
            int leading = BitOperations.LeadingZeroCount(word);
            int width = leading + 1 + parameter;
            if (width > 64 - skip)
            {
                return false;
            }
            ulong remainder = (word >> (64 - width)) & ((1UL << parameter) - 1);
            folded = ((ulong)leading << parameter) | remainder;
            Position += width;
            return true;
        }

        private bool TryPeekWord(out ulong word)
        {
            int offset = Position >> 3;
            if (offset > bytes.Length - sizeof(ulong))
            {
                word = 0;
                return false;
            }
            word = BinaryPrimitives.ReadUInt64BigEndian(bytes[offset..]);
            return true;
        }

        private bool TryReadAcrossBytes(int count, out ulong value)
        {
            value = 0;
            if ((long)Position + count > (long)bytes.Length * 8)
            {
                return false;
            }
            int remaining = count;
            while (remaining > 0)
            {
                int available = 8 - (Position & 7);
                int take = Math.Min(remaining, available);
                value = (value << take) | (uint)((bytes[Position >> 3] >> (available - take)) & ((1 << take) - 1));
                Position += take;
                remaining -= take;
            }
            return true;
        }

        public bool TryReadSigned(int count, out long value)
        {
            bool available = TryRead(count, out ulong bits);
            value = count == 0 ? 0 : (long)(bits << (64 - count)) >> (64 - count);
            return available;
        }

        public bool TryReadUnary(ref uint zeros, uint maximum, CancellationToken cancellationToken)
        {
            while ((long)Position < (long)bytes.Length * 8)
            {
                if ((Position & 8191) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                int available = 8 - (Position & 7);
                uint bits = (uint)(bytes[Position >> 3] & ((1 << available) - 1));
                int leading = Math.Min(available, BitOperations.LeadingZeroCount(bits) - (32 - available));
                if (zeros > maximum || (uint)leading > maximum - zeros)
                {
                    throw new InvalidDataException("A FLAC unary code exceeds its permitted range.");
                }
                zeros += (uint)leading;
                Position += leading;
                if (leading < available)
                {
                    Position++;
                    return true;
                }
            }
            return false;
        }
    }
}
