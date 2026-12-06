// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264CavlcTests
    {
        [Theory]
        [InlineData(0, "1")]
        [InlineData(2, "11")]
        [InlineData(4, "1111")]
        [InlineData(8, "000011")]
        [InlineData(-1, "01")]
        public void ReadsEmptyBlocksAcrossCoefficientContexts(int context, string code)
        {
            H264BitReader bits = new(H264TestBits.Rbsp(code));
            int[] coefficients = new int[context == -1 ? 4 : 16];
            Assert.Equal(0, H264Cavlc.Read(ref bits, coefficients, context));
            Assert.All(coefficients, coefficient => Assert.Equal(0, coefficient));
            bits.ReadTrailingBits();
        }

        [Theory]
        [InlineData("01 0 1", 0, 1)]
        [InlineData("01 1 000000001", 15, -1)]
        [InlineData("000101 1 1", 0, 2)]
        [InlineData("000101 01 1", 0, -2)]
        [InlineData("000101 000000000000001 1111 1", 0, -16)]
        public void ReadsSignedLevelsAndZeroRuns(string code, int position, int expected)
        {
            H264BitReader bits = new(H264TestBits.Rbsp(code));
            int[] coefficients = new int[16];
            Assert.Equal(1, H264Cavlc.Read(ref bits, coefficients, 0));
            Assert.Equal(expected, coefficients[position]);
            Assert.Equal(1, coefficients.Count(value => value != 0));
            bits.ReadTrailingBits();
        }

        [Fact]
        public void CombinesReverseLevelsWithRuns()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("001 01 101 01"));
            int[] coefficients = new int[16];
            Assert.Equal(2, H264Cavlc.Read(ref bits, coefficients, 0));
            Assert.Equal(-1, coefficients[1]);
            Assert.Equal(1, coefficients[3]);
            bits.ReadTrailingBits();
        }

        [Theory]
        [InlineData(15, 0x7fff, 0)]
        [InlineData(16, 0xffff, 7)]
        [InlineData(15, 0x7f7f, 7)]
        [InlineData(16, 0xfeff, 0)]
        [InlineData(15, 0x4219, 0)]
        [InlineData(16, 0x8185, 7)]
        [InlineData(15, 0x4000, 7)]
        [InlineData(16, 0x8000, 0)]
        public void PreservesLevelsAndBitPositionsAcrossAdjacentResidualBlocks(int length, int mask, int alignment)
        {
            int[] coefficients = new int[length];
            int[] buffer = new int[length + 2];
            Array.Fill(buffer, int.MaxValue);
            for (int lane = 0; lane < length; lane++)
            {
                coefficients[lane] = (mask & (1 << lane)) == 0 ? 0 : (lane % 4) switch
                {
                    0 => 7,
                    1 => -6,
                    2 => -7,
                    _ => 7
                };
            }
            MediaBufferAllocator allocator = new(4096);
            using H264BitWriter writer = new(allocator, 512, 0x41);
            writer.WriteBits((1u << alignment) - 1, alignment);
            int[] signs = [-1, 1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            (int Count, long End, long SignsEnd)[] positions = new (int, long, long)[12];
            for (int block = 0; block < positions.Length; block++)
            {
                Assert.True(H264CavlcWriter.TryWrite(writer, coefficients, 8, out int count));
                long end = writer.BitPosition;
                Assert.True(H264CavlcWriter.TryWrite(writer, signs, 8, out _));
                positions[block] = (count, end, writer.BitPosition);
            }
            using MediaBuffer packet = writer.Finish();
            H264BitReader reader = new(packet.Memory.Span[1..]);
            reader.ReadBits(alignment);
            int[] signBlock = new int[16];
            foreach ((int count, long end, long signsEnd) in positions)
            {
                Span<int> actual = buffer.AsSpan(1, length);
                Assert.Equal(count, H264Cavlc.Read(ref reader, actual, 8));
                Assert.True(actual.SequenceEqual(coefficients));
                Assert.Equal(end, reader.BitPosition);
                Assert.Equal(int.MaxValue, buffer[0]);
                Assert.Equal(int.MaxValue, buffer[^1]);

                Assert.Equal(3, H264Cavlc.Read(ref reader, signBlock, 8));
                Assert.Equal(signs, signBlock);
                Assert.Equal(signsEnd, reader.BitPosition);
            }
            reader.ReadTrailingBits();
        }

        [Fact]
        public void LongRunKeepsTheFirstCoefficientAtTheStartOfTheScan()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("001 01 000000 00000000001"));
            int[] coefficients = new int[16];
            Assert.Equal(2, H264Cavlc.Read(ref bits, coefficients, 0));
            Assert.Equal(-1, coefficients[0]);
            Assert.Equal(1, coefficients[15]);
            Assert.Equal(2, coefficients.Count(value => value != 0));
            bits.ReadTrailingBits();
        }

        [Theory]
        [InlineData(7, "0001")]
        [InlineData(8, "00001")]
        [InlineData(9, "000001")]
        [InlineData(10, "0000001")]
        [InlineData(11, "00000001")]
        [InlineData(12, "000000001")]
        [InlineData(13, "0000000001")]
        [InlineData(14, "00000000001")]
        public void LongRunCodesMatchTheNormativeTable(int run, string code)
        {
            H264BitReader bits = new(H264TestBits.Rbsp(code));
            Assert.Equal(run, H264CavlcTables.RunBefore[6].Read(ref bits));
            bits.ReadTrailingBits();
        }

        [Fact]
        public void ShortRunWithPartiallyBufferedCodePreservesEmulationPreventionBytes()
        {
            H264BitReader bits = new([0xff, 0, 0, 3, 1, 0x80]);
            Assert.Equal(31u, bits.ReadBits(5));
            Assert.Equal(0, H264CavlcTables.RunBefore[6].Read(ref bits));
            Assert.Equal(8, bits.BitPosition);
            Assert.Equal(1u, bits.ReadBits(24));
            bits.ReadTrailingBits();
        }

        [Fact]
        public void ShortRunWithPrefetchedWordPreservesFollowingSyntaxPosition()
        {
            H264BitReader bits = new([0xff, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77]);
            bits.ReadBits(29);
            Assert.Equal(4, H264CavlcTables.RunBefore[6].Read(ref bits));
            Assert.Equal(32, bits.BitPosition);
            Assert.Equal(0x44556677u, bits.ReadBits(32));
            Assert.Equal(64, bits.BitPosition);
        }

        [Fact]
        public void ReadsChromaDcWithItsOwnCoefficientAndZeroTables()
        {
            H264BitReader bits = new(H264TestBits.Rbsp("001 01 01 0"));
            int[] coefficients = new int[4];
            Assert.Equal(2, H264Cavlc.Read(ref bits, coefficients, -1));
            Assert.Equal(new[] { -1, 0, 1, 0 }, coefficients);
            bits.ReadTrailingBits();
        }

        [Theory]
        [InlineData(4, -1)]
        [InlineData(15, 0)]
        [InlineData(15, 2)]
        [InlineData(16, 4)]
        [InlineData(16, 8)]
        public void WritesSparseAndDenseBlocksInReverseScanOrder(int length, int context)
        {
            int[] expected = new int[length];
            int[] actual = new int[length];
            int all = (1 << length) - 1;
            MediaBufferAllocator allocator = new(4096);
            for (int index = 0; index <= length; index++)
            {
                int single = (1 << index) & all;
                foreach (int mask in new[] { single, all ^ single, (1 << index) - 1 })
                {
                    for (int position = 0; position < length; position++)
                    {
                        expected[position] = (mask & (1 << position)) == 0 ? 0 : ((position + index) % 6) switch
                        {
                            0 => 1,
                            1 => -1,
                            2 => 2,
                            3 => -7,
                            4 => 16,
                            _ => -1
                        };
                    }
                    using H264BitWriter writer = new(allocator, 128, 0x41);
                    Assert.True(H264CavlcWriter.TryWrite(writer, expected, context, out int count));
                    using MediaBuffer packet = writer.Finish();
                    H264BitReader reader = new(packet.Memory.Span[1..]);
                    Assert.Equal(expected.Count(value => value != 0), count);
                    Assert.Equal(count, H264Cavlc.Read(ref reader, actual, context));
                    Assert.Equal(expected, actual);
                    reader.ReadTrailingBits();
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(15, 4, 1)]
        [InlineData(16, 8, 3)]
        public void RunsPreserveTheNextBlocksCoefficientToken(int length, int context, int zeros)
        {
            int[] first = Enumerable.Range(0, length).Select(index => (index & 1) == 0 ? -(index + 1) : index + 1).ToArray();
            for (int index = 0; index < zeros; index++)
            {
                first[index * 4 + 1] = 0;
            }
            int[] second = new int[length];
            second[^1] = -2;
            MediaBufferAllocator allocator = new(4096);
            using H264BitWriter writer = new(allocator, 128, 0x41);
            Assert.True(H264CavlcWriter.TryWrite(writer, first, context, out int firstCount));
            Assert.True(H264CavlcWriter.TryWrite(writer, second, context, out int secondCount));
            using MediaBuffer packet = writer.Finish();
            H264BitReader reader = new(packet.Memory.Span[1..]);
            int[] actual = new int[length];
            Assert.Equal(firstCount, H264Cavlc.Read(ref reader, actual, context));
            Assert.Equal(first, actual);
            Assert.Equal(secondCount, H264Cavlc.Read(ref reader, actual, context));
            Assert.Equal(second, actual);
            reader.ReadTrailingBits();
        }

        [Fact]
        public void RejectsUnrepresentableCoefficientsBeforeWritingToken()
        {
            MediaBufferAllocator allocator = new(4096);
            using H264BitWriter writer = new(allocator, 128, 0x41);
            int[] coefficients = new int[15];
            coefficients[0] = short.MinValue - 1;
            coefficients[^1] = 1;
            Assert.Throws<ArgumentOutOfRangeException>(() => H264CavlcWriter.TryWrite(writer, coefficients, 0, out _));
            Assert.Equal(0, writer.BitPosition);
            coefficients[0] = short.MinValue;
            Assert.False(H264CavlcWriter.TryWrite(writer, coefficients, 0, out _));
        }

        [Theory]
        [InlineData("000010", 8, 16)]
        [InlineData("01 0 000000001", 0, 15)]
        [InlineData("0000000000000000", 0, 16)]
        public void RejectsInvalidTokensOrRuns(string code, int context, int length)
        {
            Assert.Throws<InvalidDataException>(() => ReadBlock(code, context, length));
        }

        private static void ReadBlock(string code, int context, int length)
        {
            H264BitReader bits = new(H264TestBits.Rbsp(code));
            H264Cavlc.Read(ref bits, new int[length], context);
        }
    }
}
