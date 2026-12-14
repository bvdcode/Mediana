// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Vp8;

namespace Mediana.Tests
{
    public class Vp8BooleanReaderTests
    {
        [Fact]
        public void RenormalizationMatchesBitwiseDecodingAcrossByteBoundaries()
        {
            byte[] data = new byte[32768];
            Random random = new(6386);
            random.NextBytes(data);
            Vp8BooleanReader reader = new(data);
            int range = 255;
            int code = data[0] << 8 | data[1];
            int next = 2;
            int remaining = 8;
            for (int index = 0; index < 100000; index++)
            {
                int probability = index % 256;
                int split = 1 + ((range - 1) * probability >> 8);
                bool bit = code >= (split << 8);
                if (bit)
                {
                    code -= split << 8;
                    range -= split;
                }
                else
                {
                    range = split;
                }
                while (range < 128)
                {
                    range <<= 1;
                    code <<= 1;
                    if (--remaining == 0)
                    {
                        code |= data[next++];
                        remaining = 8;
                    }
                }
                if (reader.Read(probability) != bit)
                {
                    Assert.Fail($"VP8 decision {index}, probability {probability}.");
                }
            }
        }

        [Fact]
        public void TruncatedPartitionFailsOnTheFirstRequiredRefill()
        {
            Vp8BooleanReader reader = new(new byte[2]);
            Assert.False(reader.Read(0));
            Assert.Throws<InvalidDataException>(() => reader.Read(64));
        }
    }
}
