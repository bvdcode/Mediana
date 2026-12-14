// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Lagarith
{
    internal readonly record struct LagarithProbabilityModel(int HeaderBytes, int Precision)
    {
        internal const int Symbols = 256;
        internal const int BucketBits = 10;
        internal const int Buckets = 1 << BucketBits;
        private const int MaximumPrecision = 23;
        private const int Binary64Mantissa = 52;

        internal static LagarithProbabilityModel Read(ReadOnlySpan<byte> input, Span<uint> cumulative, Span<byte> buckets)
        {
            LagarithProbabilityBits bits = new(input);
            ulong sum = 0;
            cumulative.Clear();
            for (int index = 1; index < cumulative.Length; index++)
            {
                uint count = bits.ReadCount();
                cumulative[index] = count;
                sum += count;
                if (count == 0)
                {
                    uint remainingZeros = bits.ReadCount();
                    if (remainingZeros > (uint)(Symbols - index))
                    {
                        throw new InvalidDataException("A Lagarith probability run exceeds the symbol alphabet.");
                    }
                    index += (int)remainingZeros;
                }
            }
            if (sum == 0 || sum > 1u << MaximumPrecision)
            {
                throw new InvalidDataException("The Lagarith probability total is outside the coding precision.");
            }
            int precision = BitOperations.Log2((uint)sum);
            if (!BitOperations.IsPow2((uint)sum))
            {
                precision++;
                Normalize(cumulative[1..], (uint)sum, precision);
            }
            for (int index = 1; index < cumulative.Length; index++)
            {
                cumulative[index] += cumulative[index - 1];
            }
            int bucketShift = Math.Max(0, precision - BucketBits);
            int symbol = 0;
            for (int bucket = 0; bucket < buckets.Length; bucket++)
            {
                uint lower = (uint)bucket << bucketShift;
                while (symbol < Symbols - 1 && cumulative[symbol + 1] <= lower)
                {
                    symbol++;
                }
                buckets[bucket] = (byte)symbol;
            }
            return new(bits.BytesRead, precision);
        }

        private static void Normalize(Span<uint> frequencies, uint sum, int precision)
        {
            uint target = 1u << precision;
            UInt128 mantissa = (((UInt128)target << Binary64Mantissa) + (sum >> 1)) / sum;
            uint normalized = 0;
            int adjustable = 0;
            for (int index = 0; index < frequencies.Length; index++)
            {
                UInt128 product = frequencies[index] * mantissa;
                int roundBit = BitOperations.Log2((ulong)(product >> (Binary64Mantissa + 1)));
                uint scaled = (uint)((product + ((UInt128)1 << roundBit)) >> Binary64Mantissa);
                frequencies[index] = scaled;
                normalized += scaled;
                if (index < 128 && scaled != 0)
                {
                    adjustable++;
                }
            }
            if (normalized > target || (normalized < target && adjustable == 0))
            {
                throw new InvalidDataException("The Lagarith probability normalization cannot reach its target.");
            }
            uint missing = target - normalized;
            for (int index = 0; missing != 0; index = (index + 1) & 127)
            {
                if (frequencies[index] != 0)
                {
                    frequencies[index]++;
                    missing--;
                }
            }
        }
    }
}
