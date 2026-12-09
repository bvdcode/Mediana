// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264BitReaderTests
    {
        [Fact]
        public void ReadsBitsAcrossBytesAndPreservesUnsignedValues()
        {
            H264BitReader bits = new([0xAB, 0xCD, 0xEF, 0x12, 0x34]);
            Assert.Equal(0xAu, bits.ReadBits(4));
            Assert.Equal(0xBCDEF123u, bits.ReadBits(32));
            Assert.Equal(4u, bits.ReadBits(4));
            Assert.True(bits.ByteAligned);
        }

        [Fact]
        public void ResumesAcrossBufferedAndEscapedBytes()
        {
            byte[] payload = [0xa5, 0xc9, 0x34, 0x7b, 0, 0, 3, 1, 0xab, 0xcd, 0x80];
            const int contentBits = 72;
            for (int split = 0; split <= contentBits; split++)
            {
                H264BitReader original = new(payload);
                for (int index = 0; index < split; index++)
                {
                    original.ReadBit();
                }
                H264BitReader resumed = new(payload, original.CreateCheckpoint());
                Assert.Equal(original.ByteAligned, resumed.ByteAligned);
                Assert.Equal(split, resumed.BitPosition);
                for (int index = split; index < contentBits; index++)
                {
                    Assert.Equal(original.ReadBit(), resumed.ReadBit());
                }
                original.ReadTrailingBits();
                resumed.ReadTrailingBits();
            }
        }

        [Fact]
        public void WideRefillPreservesAnIsolatedZeroAndTheNextPreventionSequence()
        {
            H264BitReader bits = new([0xa5, 0, 0x34, 0x7b, 0x64, 0x5e, 0x89, 0, 0, 3, 2, 0x80]);
            Assert.Equal(0xa500347bu, bits.ReadBits(32));
            Assert.Equal(0x645e8900u, bits.ReadBits(32));
            Assert.Equal(2u, bits.ReadBits(16));
            Assert.Equal(80, bits.BitPosition);
            bits.ReadTrailingBits();
        }

        [Fact]
        public void CavlcWindowResumesTheCheckedReaderAcrossPreventionBytes()
        {
            byte[] payload = Enumerable.Range(1, 160).Select(value => (byte)value).ToArray();
            payload[56] = 0;
            payload[57] = 0;
            payload[58] = 3;
            payload[59] = 2;
            payload[^1] = 0x80;
            H264BitReader expected = new(payload);
            H264BitReader actual = new(payload);
            Assert.Equal(expected.ReadBits(5), actual.ReadBits(5));
            CompareDirect(ref expected, ref actual);

            while (actual.BitPosition < 60 * 8)
            {
                Assert.Equal(expected.ReadBit(), actual.ReadBit());
                if (actual.BitPosition == 55 * 8)
                {
                    Assert.False(actual.TryOpenCavlcWindow(out _, out _, out _));
                }
            }
            CompareDirect(ref expected, ref actual);

            const int contentBits = 158 * 8;
            while (actual.BitPosition < contentBits)
            {
                Assert.Equal(expected.ReadBit(), actual.ReadBit());
            }
            actual.ReadTrailingBits();
            expected.ReadTrailingBits();
        }

        private static void CompareDirect(ref H264BitReader expected, ref H264BitReader actual)
        {
            Assert.True(actual.TryOpenCavlcWindow(out ReadOnlySpan<byte> source, out int start, out int prefix));
            H264CavlcDirectWindow window = new(source, prefix);
            for (int index = 0; index < 4; index++)
            {
                window.Ensure(19);
                Assert.Equal(expected.ReadBits(19), (uint)window.Read(19));
            }
            window.Commit(ref actual, start);
            Assert.Equal(expected.BitPosition, actual.BitPosition);
        }

        [Fact]
        public void PrefetchedBytesRemainVisibleToEndOfPayloadValidation()
        {
            Assert.Throws<InvalidDataException>(() => ReadTrailing([0x80, 0x00]));
            Assert.Throws<InvalidDataException>(() => ReadTrailing([0x80, 0x11, 0x22, 0x33]));
            Assert.Throws<InvalidDataException>(ReadBufferedCabacPadding);
        }

        private static void ReadBufferedCabacPadding()
        {
            H264BitReader bits = new([0x9f, 0x11, 0x22, 0x33]);
            bits.ReadBits(3);
            bits.ReadCabacPadding();
        }

        [Theory]
        [InlineData("8000", 1, true)]
        [InlineData("8000000300", 1, true)]
        [InlineData("80000003", 1, false)]
        [InlineData("dee0", 7, true)]
        public void CompatibleCabacPaddingReportsExtraData(string hex, int bitsRead, bool recovered)
        {
            H264BitReader bits = new(Convert.FromHexString(hex));
            bits.ReadBits(bitsRead);
            Assert.Equal(recovered, bits.ReadCabacPadding(allowExtraTrailingData: true));
            Assert.False(bits.MoreRbspData());
        }

        [Theory]
        [InlineData("00000304")]
        [InlineData("000000")]
        public void CompatibleCabacPaddingRejectsMalformedEscapes(string hex)
        {
            byte[] bytes = Convert.FromHexString(hex);
            Assert.Throws<InvalidDataException>(() =>
            {
                H264BitReader bits = new(bytes);
                bits.ReadCabacPadding(allowExtraTrailingData: true);
            });
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void RemovesValidEmulationPreventionBytes(byte value)
        {
            H264BitReader bits = new([0, 0, 3, value, 0x80]);
            Assert.Equal(0u, bits.ReadBits(16));
            Assert.Equal(value, bits.ReadBits(8));
            Assert.False(bits.MoreRbspData());
            bits.ReadTrailingBits();
        }

        [Theory]
        [InlineData(new byte[] { 0, 0, 0 })]
        [InlineData(new byte[] { 0, 0, 1 })]
        [InlineData(new byte[] { 0, 0, 2 })]
        [InlineData(new byte[] { 0, 0, 3 })]
        [InlineData(new byte[] { 0, 0, 3, 4 })]
        public void RejectsInvalidEmulationPrevention(byte[] data) =>
            Assert.Throws<InvalidDataException>(() => ReadAllBytes(data));

        [Fact]
        public void ReadsGolombValuesAndTrailingBits()
        {
            H264BitReader bits = new([0b10100110, 0b01000010, 0b11000000]);
            Assert.Equal(0, bits.ReadUe());
            Assert.Equal(1, bits.ReadUe());
            Assert.Equal(2, bits.ReadUe());
            Assert.Equal(2, bits.ReadSe());
            Assert.Equal(-2, bits.ReadSe());
            Assert.False(bits.MoreRbspData());
            bits.ReadTrailingBits();
        }

        [Fact]
        public void RejectsMissingStopBitAndTruncatedGolomb()
        {
            Assert.Throws<InvalidDataException>(() => ReadTrailing([0]));
            Assert.Throws<InvalidDataException>(() => ReadGolomb([0]));
            Assert.Throws<InvalidDataException>(() => ReadTrailing([0x81]));
            Assert.Throws<InvalidDataException>(() => ReadTrailing([0x80, 0]));
        }

        private static void ReadAllBytes(byte[] data)
        {
            H264BitReader bits = new(data);
            for (int index = 0; index < data.Length; index++)
            {
                bits.ReadBits(8);
            }
        }

        [Fact]
        public void CabacAlignmentRequiresOnesAndPreservesTheNextByte()
        {
            for (int prefix = 0; prefix < 8; prefix++)
            {
                H264BitReader bits = new([0xff, 0x65]);
                bits.ReadBits(prefix);
                bits.AlignOne();
                Assert.True(bits.ByteAligned);
                Assert.Equal(prefix == 0 ? 0xffu : 0x65u, bits.ReadBits(8));
                if (prefix != 0)
                {
                    Assert.Throws<InvalidDataException>(() => ReadCabacAlignment(prefix));
                }
            }
        }

        private static void ReadCabacAlignment(int prefix)
        {
            H264BitReader bits = new([0xfe]);
            bits.ReadBits(prefix);
            bits.AlignOne();
        }

        private static void ReadTrailing(byte[] data)
        {
            H264BitReader bits = new(data);
            bits.ReadTrailingBits();
        }

        private static void ReadGolomb(byte[] data)
        {
            H264BitReader bits = new(data);
            bits.ReadUe();
        }
    }
}
