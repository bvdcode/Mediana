// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Ffv1;

namespace Mediana.Tests
{
    public class Ffv1RiceReaderTests
    {
        [Fact]
        public void ReadsUnalignedWordsAcrossTheShortTail()
        {
            Ffv1RiceReader reader = new([0xAB, 0xCD, 0xEF, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC]);
            Assert.Equal(85, reader.Read(7));
            Assert.Equal(0xE6F789, reader.Read(24));
            Assert.Equal(0x1A2B3C, reader.Read(24));
            Assert.Equal(0, reader.Read(0));
        }

        [Fact]
        public void EscapeConsumesTwelveZerosAndExactlyEightPayloadBits()
        {
            Ffv1RiceReader reader = new([0xC0, 0x01, 0x4B]);
            Assert.Equal(0, reader.ReadSigned(0));
            Assert.Equal(2, reader.Read(2));
            Assert.Equal(88, reader.ReadSigned(0));
            Assert.True(reader.ReadBit());
        }

        [Fact]
        public void ATruncatedEscapeDoesNotReadPadding()
        {
            Assert.Throws<InvalidDataException>(() => new Ffv1RiceReader([0, 0]).ReadSigned(0));
        }
    }
}
