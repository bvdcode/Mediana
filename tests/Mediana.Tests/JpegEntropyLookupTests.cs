// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;

namespace Mediana.Tests
{
    public class JpegEntropyLookupTests
    {
        [Fact]
        public void CanonicalCodesOfEveryLengthCanEndRightBeforeAnyMarker()
        {
            byte[] counts = Enumerable.Repeat((byte)1, 16).ToArray();
            byte[] symbols = Enumerable.Range(1, 16).Select(value => (byte)(value * 7)).ToArray();
            JpegHuffmanTable table = new(counts, symbols);
            for (int length = 1; length <= 16; length++)
            {
                for (int prefix = 0; prefix < 8; prefix++)
                {
                    int bitCount = prefix + length;
                    byte[] packed = new byte[(bitCount + 7) / 8];
                    packed.AsSpan().Fill(255);
                    packed[(bitCount - 1) / 8] ^= (byte)(128 >> ((bitCount - 1) % 8));
                    List<byte> bytes = [];
                    foreach (byte value in packed)
                    {
                        bytes.Add(value);
                        if (value == 255) { bytes.Add(0); }
                    }
                    int marker = bytes.Count;
                    bytes.AddRange([255, 208, 1, 2, 3, 4]);
                    JpegEntropyReader reader = new(bytes.ToArray(), 0);
                    Assert.Equal((1 << prefix) - 1, reader.ReadBits(prefix));
                    Assert.Equal(symbols[length - 1], table.Decode(ref reader));
                    reader.Align();
                    Assert.Equal(marker, reader.Position);
                }
            }
        }

        [Fact]
        public void CombinedSequentialLookupMatchesSeparateCodeAndAmplitudeReads()
        {
            JpegHuffmanTable table = new([1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0],
                [3, 2, 1, 0, 4, 5, 6, 7, 8, 9, 10, 11]);
            for (int prefix = 0; prefix < 512; prefix++)
            {
                byte[] data = [(byte)(prefix >> 1), (byte)((prefix & 1) << 7), 0x6d, 0x53, 0x89];
                if (data[0] == 255) { data = [255, 0, .. data[1..]]; }
                JpegEntropyReader separate = new(data, 0);
                JpegEntropyReader combined = new(data, 0);
                int category = table.Decode(ref separate);
                int expected = separate.Receive(category);
                Assert.Equal(category, table.DecodeSequential(ref combined, out int value));
                Assert.Equal(expected, value);
                Assert.Equal(separate.ReadBits(8), combined.ReadBits(8));
            }
        }

        [Fact]
        public void IncompleteLongCodeCannotUseBitsFromMarkerOrFollowingScan()
        {
            byte[] counts = new byte[16];
            counts[15] = 1;
            JpegHuffmanTable table = new(counts, [0]);
            Assert.Throws<InvalidDataException>(() =>
            {
                JpegEntropyReader reader = new([0, 255, 208, 0, 0, 0, 0], 0);
                table.Decode(ref reader);
            });
        }

        [Fact]
        public void StuffedBytesAndFourByteReadsAgreeAcrossArbitraryBitOffsets()
        {
            Random random = new(37);
            byte[] data = new byte[8000];
            random.NextBytes(data);
            List<byte> stream = [];
            foreach (byte value in data)
            {
                stream.Add(value);
                if (value == 255) { stream.Add(0); }
            }
            JpegEntropyReader reader = new(stream.ToArray(), 0);
            for (int offset = 0; offset < data.Length * 8;)
            {
                int width = Math.Min(random.Next(1, 17), data.Length * 8 - offset);
                int expected = 0;
                for (int i = 0; i < width; i++, offset++)
                {
                    expected = expected * 2 + ((data[offset / 8] >> (7 - offset % 8)) & 1);
                }
                Assert.Equal(expected, reader.ReadBits(width));
            }
            reader.Align();
            Assert.Equal(stream.Count, reader.Position);
        }

        [Fact]
        public void ExtraWholeBytesAreNeverPadding()
        {
            Assert.Throws<InvalidDataException>(() =>
            {
                JpegEntropyReader reader = new([127, 1, 2, 3], 0);
                _ = reader.PeekPrefix(16);
                reader.ReadBits(1);
                reader.Align();
            });
        }
    }
}
