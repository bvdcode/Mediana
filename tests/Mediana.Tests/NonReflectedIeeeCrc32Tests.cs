// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats;

namespace Mediana.Tests
{
    public class NonReflectedIeeeCrc32Tests
    {
        [Fact]
        public void StandardCheckValuesUseTheCallerSuppliedInitialState()
        {
            Assert.Equal(0x89A1897FU, NonReflectedIeeeCrc32.Compute("123456789"u8));
            Assert.Equal(0x0376E6E7U, NonReflectedIeeeCrc32.Append(uint.MaxValue, "123456789"u8));
        }

        [Fact]
        public void EverySplitAndWordAlignmentPreserveTheBitwiseRemainder()
        {
            byte[] data = new byte[185];
            new Random(24).NextBytes(data);
            const uint initial = 0x0fa53c71;
            for (int origin = 0; origin < sizeof(ulong); origin++)
            {
                ReadOnlySpan<byte> input = data.AsSpan(origin);
                uint expected = Bitwise(initial, input);
                for (int split = 0; split <= input.Length; split++)
                {
                    uint prefix = NonReflectedIeeeCrc32.Append(initial, input[..split]);
                    Assert.Equal(expected, NonReflectedIeeeCrc32.Append(prefix, input[split..]));
                }
            }
        }

        private static uint Bitwise(uint checksum, ReadOnlySpan<byte> data)
        {
            const uint polynomial = 0x04c11db7;
            foreach (byte value in data)
            {
                checksum ^= (uint)value << 24;
                for (int bit = 0; bit < 8; bit++)
                {
                    checksum = (checksum & 0x8000_0000U) != 0 ? (checksum << 1) ^ polynomial : checksum << 1;
                }
            }
            return checksum;
        }
    }
}
