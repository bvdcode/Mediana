// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;

namespace Mediana.Tests
{
    public class JpegAcRunTests
    {
        private static JpegHuffmanTable CreateTable() =>
            new([1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [1, 2, 17, 0]);

        [Fact]
        public void RunsStopBeforeEndOfBlockAndFollowRedefinedSymbols()
        {
            JpegHuffmanTable ac = CreateTable();
            // 01 | 00 | 10 11 | 110 0 | 1110
            byte[] encoded = [0x4B, 0xCE, 0, 0, 0, 0, 0, 0];
            JpegEntropyReader bits = new(encoded, 0);
            bits.PeekPrefix(10);
            int[] coefficients = new int[64];
            Assert.Equal(6, ac.DecodeShortRuns(ref bits, 1, coefficients));
            Assert.Equal(1, coefficients[JpegTransform.Zigzag[1]]);
            Assert.Equal(-1, coefficients[JpegTransform.Zigzag[2]]);
            Assert.Equal(3, coefficients[JpegTransform.Zigzag[3]]);
            Assert.Equal(0, coefficients[JpegTransform.Zigzag[4]]);
            Assert.Equal(-1, coefficients[JpegTransform.Zigzag[5]]);
            Assert.Equal(0, ac.DecodeSequential(ref bits, out _));
            ac.Define([1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [17, 2, 1, 0]);
            bits = new(encoded, 0);
            bits.PeekPrefix(10);
            Array.Clear(coefficients);
            Assert.Equal(7, ac.DecodeShortRuns(ref bits, 1, coefficients));
            Assert.Equal(0, coefficients[JpegTransform.Zigzag[1]]);
            Assert.Equal(1, coefficients[JpegTransform.Zigzag[2]]);
            Assert.Equal(-1, coefficients[JpegTransform.Zigzag[4]]);
            Assert.Equal(3, coefficients[JpegTransform.Zigzag[5]]);
            Assert.Equal(-1, coefficients[JpegTransform.Zigzag[6]]);
        }

        [Fact]
        public void ShortRunCannotCrossBlockBoundaryOrConsumeTheFollowingBlock()
        {
            JpegHuffmanTable ac = CreateTable();
            JpegEntropyReader bits = new([0x4B, 0xCE, 0, 0, 0, 0, 0, 0], 0);
            bits.PeekPrefix(10);
            int[] coefficients = new int[64];
            Assert.Equal(63, ac.DecodeShortRuns(ref bits, 63, coefficients));
            Assert.Equal(1, ac.DecodeSequential(ref bits, out int first));
            Assert.Equal(1, first);
            Assert.Equal(1, ac.DecodeSequential(ref bits, out int second));
            Assert.Equal(-1, second);
        }
    }
}
