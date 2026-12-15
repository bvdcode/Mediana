// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264EncodingSyntaxTests
    {
        [Fact]
        public void CavlcLevelCodesPreserveAllBaselineBitsAlignmentsAndRejection() => H264CavlcLevelTestInput.Verify();

        [Theory]
        [InlineData(-1, 4)]
        [InlineData(0, 16)]
        [InlineData(1, 15)]
        [InlineData(2, 16)]
        [InlineData(4, 16)]
        [InlineData(8, 16)]
        public void CavlcSparseDenseAndEscapeLevelsRoundTrip(int neighborCount, int size)
        {
            Random random = new(342 + neighborCount);
            MediaBufferAllocator allocator = new(65536);
            for (int iteration = 0; iteration < 300; iteration++)
            {
                int[] levels = new int[size];
                for (int index = 0; index < size; index++)
                {
                    int magnitude = (iteration % 3) switch { 0 => 1, 1 => 40, _ => 2047 };
                    levels[index] = random.Next(3) == 0 ? 0 : random.Next(-magnitude, magnitude + 1);
                }
                using H264BitWriter bits = new(allocator, 4096, 0x65);
                Assert.True(H264CavlcWriter.TryWrite(bits, levels, neighborCount, out int count));
                Assert.Equal(levels.Count(level => level != 0), count);
                using MediaBuffer nal = bits.Finish();
                H264BitReader reader = H264Nal.Payload(nal.Memory.Span, 5);
                int[] actual = new int[size];
                Assert.Equal(count, H264Cavlc.Read(ref reader, actual, neighborCount, maximumPrefix: 15));
                Assert.Equal(levels, actual);
                reader.ReadTrailingBits();
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ChromaTransitionsStayWithinBaselineSyntax(bool reverse) =>
            await H264BaselineEncodingTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264"), reverse);

        [Theory]
        [InlineData(2064, true)]
        [InlineData(-2064, true)]
        [InlineData(2065, false)]
        [InlineData(-2065, false)]
        [InlineData(3264, false)]
        [InlineData(-3264, false)]
        public void CavlcRejectsLevelsBeyondBaselinePrefix(int level, bool expected)
        {
            MediaBufferAllocator allocator = new(4096);
            using H264BitWriter bits = new(allocator, 4096, 0x65);
            Assert.Equal(expected, H264CavlcWriter.TryWrite(bits, [level, 0, 0, 0], -1, out int count));
            Assert.Equal(1, count);
            if (expected)
            {
                using MediaBuffer nal = bits.Finish();
                H264BitReader reader = H264Nal.Payload(nal.Memory.Span, 5);
                Span<int> actual = stackalloc int[4];
                Assert.Equal(1, H264Cavlc.Read(ref reader, actual, -1, maximumPrefix: 15));
                Assert.Equal(level, actual[0]);
                reader.ReadTrailingBits();
            }
            bits.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void EveryQuantizerTransitionHasLegalDeltaAndExactResult()
        {
            MediaBufferAllocator allocator = new(4096);
            for (int previous = 0; previous < 52; previous++)
            {
                for (int current = 0; current < 52; current++)
                {
                    using H264BitWriter bits = new(allocator, 4096, 0x65);
                    H264MacroblockEncoding.WriteQuantizerDelta(bits, previous, current);
                    using MediaBuffer nal = bits.Finish();
                    H264BitReader reader = H264Nal.Payload(nal.Memory.Span, 5);
                    int delta = reader.ReadSe();
                    Assert.InRange(delta, -26, 25);
                    Assert.Equal(current, (previous + delta + 52) % 52);
                    reader.ReadTrailingBits();
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ExpGolombValuesPreserveTheNextFieldAcrossRefillsAndPreventionBytes()
        {
            MediaBufferAllocator allocator = new(16384);
            for (int prefix = 0; prefix < 56; prefix++)
            {
                using H264BitWriter writer = new(allocator, 4096, 0x67);
                writer.WriteBits((1UL << prefix) - 1, prefix);
                for (int width = 0; width < 31; width++)
                {
                    writer.WriteUnsigned((1u << width) - 1);
                    writer.WriteUnsigned((2u << width) - 2);
                    writer.WriteUnsigned(0);
                }
                writer.WriteUnsigned(int.MaxValue);
                writer.WriteBits(0x5a, 8);
                using MediaBuffer encoded = writer.Finish();
                H264BitReader bits = H264Nal.Payload(encoded.Memory.Span, 7);
                for (int i = 0; i < prefix; i++) { Assert.Equal(1, bits.ReadBit()); }
                for (int width = 0; width < 31; width++)
                {
                    Assert.Equal((1 << width) - 1, bits.ReadUe());
                    Assert.Equal((int)((2u << width) - 2), bits.ReadUe());
                    Assert.Equal(0, bits.ReadUe(0));
                }
                Assert.Equal(int.MaxValue, bits.ReadUe());
                Assert.Equal(0x5au, bits.ReadBits(8));
                bits.ReadTrailingBits();
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(17u, 16)]
        [InlineData(2147483648u, int.MaxValue)]
        [InlineData(uint.MaxValue, int.MaxValue)]
        public void ExpGolombValuesAboveTheSyntaxLimitAreRejected(uint encodedValue, int maximum)
        {
            MediaBufferAllocator allocator = new(16384);
            using H264BitWriter writer = new(allocator, 4096, 0x67);
            writer.WriteBits(5, 3);
            writer.WriteUnsigned(encodedValue);
            writer.WriteBits(0x55555555, 32);
            using MediaBuffer encoded = writer.Finish();
            Assert.Throws<InvalidDataException>(() =>
            {
                H264BitReader bits = H264Nal.Payload(encoded.Memory.Span, 7);
                bits.ReadBits(3);
                bits.ReadUe(maximum);
            });
        }

        [Fact]
        public void ExpGolombAndEmulationPreventionPreserveRbsp()
        {
            MediaBufferAllocator allocator = new(16384);
            using H264BitWriter writer = new(allocator, 8192, 0x67);
            uint[] values = [0, 1, 2, 255, 65535, int.MaxValue];
            foreach (uint value in values)
            {
                writer.WriteUnsigned(value);
            }
            writer.WriteBits(0, 32);
            writer.WriteBits(1, 24);
            writer.WriteSigned(-777);
            using MediaBuffer encoded = writer.Finish();
            H264BitReader reader = H264Nal.Payload(encoded.Memory.Span, 7);
            foreach (uint value in values)
            {
                Assert.Equal(value, (uint)reader.ReadUe());
            }
            Assert.Equal(0U, reader.ReadBits(32));
            Assert.Equal(1U, reader.ReadBits(24));
            Assert.Equal(-777, reader.ReadSe());
            reader.ReadTrailingBits();
        }
    }
}
