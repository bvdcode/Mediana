// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Images.Xcf;

namespace Mediana.Codecs.Raster.Tests
{
    public class XcfPreviewTests
    {
        [Theory]
        [InlineData("xcf-legacy-raw", "xcf-legacy")]
        [InlineData("xcf-modern-rle", "xcf-modern")]
        [InlineData("xcf-modern-zlib", "xcf-modern")]
        public async Task MatchesMaskedAndClippedLayerCompositionAcrossTileBoundaries(string fixture, string reference)
        {
            byte[] encoded = await ReadAsync(fixture + ".xcf");
            byte[] expected = await ReadAsync(reference + ".rgba");
            XcfImageDecoder decoder = new();
            ImageDecodeContext context = new([decoder]);
            MediaBufferAllocator allocator = new(32 * 1024);
            using (VideoFrame actual = await context.DecodeAsync(encoded, new(), allocator))
            {
                Assert.Equal(67, actual.Format.Width);
                Assert.Equal(5, actual.Format.Height);
                Assert.Equal(VideoColorInfo.Srgb, actual.Format.Color);
                Assert.Equal(expected, actual.Data.ToArray());
                Assert.Equal(expected.Length, allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            ImageInfo info = await decoder.ReadInfoAsync(encoded);
            Assert.Equal("xcf", info.FormatId);
            Assert.Equal(67, info.Width);
            Assert.Equal(5, info.Height);
        }

        [Fact]
        public async Task RejectsTruncatedPixelsUnsupportedPrecisionAndPixelLimits()
        {
            byte[] encoded = await ReadAsync("xcf-modern-rle.xcf");
            XcfImageDecoder decoder = new();
            MediaBufferAllocator allocator = new(32 * 1024);
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.DecodeAsync(encoded.AsMemory(0, encoded.Length - 1), new(), allocator).AsTask());
            await Assert.ThrowsAsync<InvalidDataException>(() => decoder.DecodeAsync(encoded, new() { MaximumPixels = 334 }, allocator).AsTask());
            BinaryPrimitives.WriteUInt32BigEndian(encoded.AsSpan(26), 250);
            await Assert.ThrowsAsync<NotSupportedException>(() => decoder.DecodeAsync(encoded, new(), allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static Task<byte[]> ReadAsync(string fileName) => File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", fileName));
    }
}
