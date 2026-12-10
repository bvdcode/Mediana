// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcPictureStorageTests
    {
        [Theory]
        [InlineData("main8")]
        [InlineData("main10")]
        public async Task PublishedSamplesShareTheReferenceBufferAndOutliveThePicture(string name)
        {
            await HevcPictureStorageTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data"), name);
        }

        [Theory]
        [InlineData("main8")]
        [InlineData("main10")]
        public async Task PublicationFreezesWritablePlanesAndFailedAllocationDoesNotLeak(string name)
        {
            SequenceParameters sequence = await HevcPictureStorageTestInput.ReadSequenceAsync(Path.Combine(AppContext.BaseDirectory, "Data"), name);
            MediaBufferAllocator insufficient = new(1);
            Assert.Throws<MediaMemoryLimitException>(() => new DecodedPicture(sequence, insufficient));
            Assert.Equal(0, insufficient.AllocatedBytes);
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (DecodedPicture picture = new(sequence, allocator))
            using (MediaBuffer buffer = picture.PublishPixels())
            {
                if (sequence.LumaBitDepth == 8) { Assert.Throws<InvalidOperationException>(() => picture.Luma.ByteView.Samples.Clear()); }
                else { Assert.Throws<InvalidOperationException>(() => picture.Luma.WordView.Samples.Clear()); }
                Assert.Throws<InvalidOperationException>(() => picture.Luma.Neighbour(0, 0));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void BorrowingAnEmptyPixelBufferCannotStartAnUnbudgetedRental()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SamplePlane(4, 4, 8, Memory<byte>.Empty));
        }

        [Theory]
        [InlineData(8)]
        [InlineData(16)]
        public void IntraBorderReadsKeepUnavailableCellsAndPictureEdgesSeparate(int depth)
        {
            using SamplePlane plane = new(16, 16, depth);
            int[] pixels = new int[16];
            for (int i = 0; i < pixels.Length; i++) { pixels[i] = i + 100; }
            plane.Store(8, 0, 4, pixels, new int[16]);
            plane.Store(4, 0, 4, pixels, new int[16]);
            plane.Store(4, 4, 4, pixels, new int[16]);
            plane.Store(4, 8, 4, pixels, new int[16]);
            int[] top = new int[9];
            int[] left = new int[9];

            Assert.False(plane.ReadIntraReferences(8, 4, top, left, uint.MaxValue, 0b01, cornerAllowed: true));
            Assert.Equal(new int[] { 115, 112, 113, 114, 115, -1, -1, -1, -1 }, top);
            Assert.Equal(new int[] { 115, 103, 107, 111, 115, -1, -1, -1, -1 }, left);
            Assert.False(plane.ReadIntraReferences(12, 0, top, left, uint.MaxValue, uint.MaxValue, cornerAllowed: true));
            Assert.All(top, sample => Assert.Equal(-1, sample));
        }

        [Theory]
        [InlineData(8)]
        [InlineData(10)]
        public void ReducedDepthPcmStoresRectangularChromaDirectlyInThePicture(int bitDepth)
        {
            byte[] raw = new byte[24];
            for (int i = 0; i < raw.Length; i += 3)
            {
                raw[i + 1] = 0x1a;
                raw[i + 2] = 0xbf;
            }
            BitReader bits = new(new ArraySegment<byte>(raw));
            using SamplePlane plane = new(16, 16, bitDepth);

            plane.ReadPcm(bits, 4, 4, 4, 8, 6);

            Assert.Equal(0, bits.BitsRemaining);
            int shift = bitDepth - 6;
            for (int y = 4; y < 12; y++)
            {
                Assert.Equal(0, plane.Neighbour(4, y));
                Assert.Equal(1 << shift, plane.Neighbour(5, y));
                Assert.Equal(42 << shift, plane.Neighbour(6, y));
                Assert.Equal(63 << shift, plane.Neighbour(7, y));
            }
            Assert.Equal(-1, plane.Neighbour(8, 4));
            Assert.Equal(-1, plane.Neighbour(4, 12));
        }
    }
}
