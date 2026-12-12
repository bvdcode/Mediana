// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Lagarith
{
    internal ref struct LagarithRangeDecoder : ILagarithSymbolReader
    {
        private const uint InitialRange = 0x80000000;
        private const uint RefillRange = InitialRange >> 8;
        private readonly ReadOnlySpan<byte> data;
        private readonly ReadOnlySpan<uint> cumulative;
        private readonly ReadOnlySpan<byte> buckets;
        private readonly int precision;
        private readonly int bucketShift;
        private readonly uint firstFrequency;
        private readonly uint lastCumulative;
        private int position;
        private uint range;
        private uint code;

        internal LagarithRangeDecoder(ReadOnlySpan<byte> data, ReadOnlySpan<uint> cumulative,
            ReadOnlySpan<byte> buckets, int precision)
        {
            if (data.Length < sizeof(uint))
            {
                throw new InvalidDataException("The Lagarith range seed is truncated.");
            }
            this.data = data;
            this.cumulative = cumulative;
            this.buckets = buckets;
            this.precision = precision;
            bucketShift = Math.Max(0, precision - LagarithProbabilityModel.BucketBits);
            firstFrequency = cumulative[1];
            lastCumulative = cumulative[255];
            position = sizeof(uint) - 1;
            range = InitialRange;
            code = BinaryPrimitives.ReadUInt32BigEndian(data) >> 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadSymbol()
        {
            if (range <= RefillRange)
            {
                Refill();
            }
            uint unit = range >> precision;
            uint firstEnd = unit * firstFrequency;
            if (code < firstEnd)
            {
                range = firstEnd;
                return 0;
            }
            uint highestStart = unit * lastCumulative;
            if (code >= highestStart)
            {
                code -= highestStart;
                range -= highestStart;
                return 255;
            }
            int symbol = buckets[(int)(code / (unit << bucketShift))];
            uint upper;
            while ((upper = unit * cumulative[symbol + 1]) <= code)
            {
                symbol++;
            }
            uint lower = unit * cumulative[symbol];
            range = upper - lower;
            code -= lower;
            return (byte)symbol;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Refill()
        {
            do
            {
                if (position >= data.Length - 1)
                {
                    throw new InvalidDataException("The Lagarith range data is truncated.");
                }
                ushort word = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
                code = (code << 8) | (byte)(word >> 1);
                range <<= 8;
                position++;
            }
            while (range <= RefillRange);
        }
    }
}
