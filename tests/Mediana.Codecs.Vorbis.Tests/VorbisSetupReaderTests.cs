// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.Vorbis.Tests
{
    public class VorbisSetupReaderTests
    {
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void FullCodeTreeAcceptsLastLeafButRejectsOneExtra(bool ordered, bool sparse)
        {
            byte[] complete = Setup(ordered, sparse, 2);
            Assert.False(Assert.Single(Read(complete)));
            byte[] overfull = Setup(ordered, sparse, 3);
            InvalidDataException error = Assert.Throws<InvalidDataException>(() => Read(overfull));
            Assert.Contains("oversubscribed", error.Message, StringComparison.Ordinal);
            for (int bytes = 0; bytes < complete.Length; bytes++)
            {
                Assert.Throws<InvalidDataException>(() => Read(complete[..bytes]));
            }
        }

        [Fact]
        public void EveryOffsetAndWidthMatchesIndividualBitsIncludingTheWindowTail()
        {
            byte[] data = new byte[21];
            new Random(123).NextBytes(data);
            for (int offset = 0; offset <= data.Length * 8; offset++)
            {
                VorbisBitReader reader = new(data);
                reader.Skip(offset);
                uint expected = 0;
                for (int count = 0; count <= 32; count++)
                {
                    bool fits = offset + count <= data.Length * 8;
                    Assert.Equal(fits, reader.TryPeek(count, out uint bits));
                    if (fits)
                    {
                        if (count > 0)
                        {
                            int bit = offset + count - 1;
                            expected |= (uint)(data[bit / 8] >> (bit % 8) & 1) << (count - 1);
                        }
                        Assert.Equal(expected, bits);
                    }
                }
                Assert.Equal(data.Length * 8 - offset, reader.Remaining);
            }
        }

        private static bool[] Read(byte[] data)
        {
            VorbisBitReader reader = new(data);
            return VorbisSetupReader.Read(ref reader, 1, default);
        }

        private static byte[] Setup(bool ordered, bool sparse, int lastLeaves)
        {
            byte[] data = new byte[128];
            int bit = 0;
            void Write(int value, int count)
            {
                for (int i = 0; i < count; i++, bit++)
                {
                    data[bit / 8] |= (byte)((value >> i & 1) << (bit % 8));
                }
            }

            int unused = sparse ? 39 : 0;
            int entries = 31 + lastLeaves + unused;
            Write(0, 8);
            Write(0x564342, 24);
            Write(1, 16);
            Write(entries, 24);
            Write(ordered ? 1 : 0, 1);
            if (ordered)
            {
                Write(0, 5);
                for (int index = 0; index < 32; index++)
                {
                    Write(index == 31 ? lastLeaves : 1, VorbisBitReader.ILog((uint)(entries - index)));
                }
            }
            else
            {
                Write(sparse ? 1 : 0, 1);
                bit += unused;
                for (int index = 0; index < entries - unused; index++)
                {
                    if (sparse)
                    {
                        Write(1, 1);
                    }
                    Write(Math.Min(index, 31), 5);
                }
            }
            bit += 4 + 6 + 16;
            bit += 6;
            Write(1, 16);
            bit += 5 + 2 + 4;
            bit += 6 + 16 + 3 * 24 + 6 + 8 + 4;
            bit += 6 + 16 + 4 + 3 * 8;
            bit += 6 + 1 + 16 + 16 + 8;
            Write(1, 1);
            return data[..((bit + 7) / 8)];
        }
    }
}
