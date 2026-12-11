// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;

namespace Mediana.Codecs.ProRes
{
    internal ref struct ProResBitReader(ReadOnlySpan<byte> data)
    {
        private const int MaximumPrefixZeros = 25;
        private const int MaximumSuffixBits = 25;
        private const int MaximumPaddingBits = 31;
        private ReadOnlySpan<byte> unread = data;
        private ulong window;
        private int available;

        public bool EndOfData
        {
            get
            {
                if (unread.Length >= sizeof(uint) || available + unread.Length * 8 > MaximumPaddingBits)
                {
                    return false;
                }
                Refill();
                return window == 0;
            }
        }

        public uint Read(int count)
        {
            if ((uint)count > 32)
            {
                throw new InvalidDataException("The ProRes coefficient stream is truncated.");
            }
            if (count == 0)
            {
                return 0;
            }
            if (count > available)
            {
                Refill();
                if (count > available)
                {
                    throw new InvalidDataException("The ProRes coefficient stream is truncated.");
                }
            }
            uint result = (uint)(window >> (64 - count));
            Consume(count);
            return result;
        }

        private void Consume(int count)
        {
            window <<= count;
            available -= count;
        }

        private void Refill()
        {
            Debug.Assert(available is >= 0 and < 32);
            if (unread.Length >= sizeof(uint))
            {
                window |= (ulong)BinaryPrimitives.ReadUInt32BigEndian(unread) << (32 - available);
                unread = unread[sizeof(uint)..];
                available += 32;
                return;
            }
            for (int index = 0; index < unread.Length; index++)
            {
                window |= (ulong)unread[index] << (56 - available);
                available += 8;
            }
            unread = [];
        }

        public int Symbol(ProResCodebook codebook)
        {
            (int lastRiceQ, int riceOrder, int expOrder) = codebook;
            if (available <= MaximumPrefixZeros)
            {
                Refill();
            }
            int prefix = BitOperations.LeadingZeroCount(window);
            if (available <= MaximumPrefixZeros && prefix >= available)
            {
                throw new InvalidDataException("The ProRes coefficient stream is truncated.");
            }
            if (prefix > MaximumPrefixZeros)
            {
                throw new InvalidDataException("The ProRes coefficient code exceeds its numeric range.");
            }
            Consume(prefix + 1);
            if (prefix <= lastRiceQ)
            {
                return checked((prefix << riceOrder) + (int)Read(riceOrder));
            }
            int expPrefix = prefix - lastRiceQ - 1;
            int suffixBits = expPrefix + expOrder;
            if (suffixBits > MaximumSuffixBits)
            {
                throw new InvalidDataException("The ProRes exponential code exceeds its numeric range.");
            }
            return checked((1 << suffixBits) + (int)Read(suffixBits) - (1 << expOrder) + ((lastRiceQ + 1) << riceOrder));
        }
    }
}
