// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Lagarith
{
    internal ref struct LagarithProbabilityBits(ReadOnlySpan<byte> input)
    {
        private readonly ReadOnlySpan<byte> input = input;
        private int byteIndex;
        private int shift = 7;

        internal readonly int BytesRead => byteIndex + (shift == 7 ? 0 : 1);

        internal uint ReadCount()
        {
            int length = 0;
            int weight = 1;
            int nextWeight = 2;
            bool previous = false;
            for (int bit = 0; bit < 8; bit++)
            {
                bool current = ReadBit() != 0;
                if (current && previous)
                {
                    if (length > 32)
                    {
                        break;
                    }
                    uint count = 1;
                    for (int i = 1; i < length; i++)
                    {
                        count = (count << 1) | ReadBit();
                    }
                    return count - 1;
                }
                if (current)
                {
                    length += weight;
                }
                previous = current;
                (weight, nextWeight) = (nextWeight, weight + nextWeight);
            }
            throw new InvalidDataException("A Lagarith probability count has an invalid Fibonacci prefix.");
        }

        private uint ReadBit()
        {
            if (byteIndex >= input.Length)
            {
                throw new InvalidDataException("The Lagarith probability header is truncated.");
            }
            uint value = (uint)(input[byteIndex] >> shift) & 1;
            if (--shift < 0)
            {
                shift = 7;
                byteIndex++;
            }
            return value;
        }
    }
}
