// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Images.Metadata;

namespace Mediana.Codecs.Raster.Tests
{
    public class PsdThumbnailTests
    {
        [Theory]
        [InlineData("psd")]
        [InlineData("psb")]
        public async Task EmbeddedJpegDecodesWithoutUsingCanvasPixels(string extension)
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] file = await File.ReadAllBytesAsync(Path.Combine(directory, $"metadata-reference.{extension}"));
            byte[] original = await File.ReadAllBytesAsync(Path.Combine(directory, "metadata-preview.jpg"));
            MediaBufferAllocator allocator = new(1024 * 1024);
            PsdThumbnailImageDecoder decoder = new();
            Assert.Equal(37, (await decoder.ReadInfoAsync(file)).Width);
            using (VideoFrame preview = await decoder.DecodeAsync(file, new() { MaximumPixels = 35 }, allocator))
            using (VideoFrame expected = await new JpegImageDecoder().DecodeAsync(original, new(), allocator))
            {
                Assert.Equal(7, preview.Format.Width);
                Assert.Equal(5, preview.Format.Height);
                Assert.Equal(expected.Data.ToArray(), preview.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await decoder.DecodeAsync(file, new() { MaximumPixels = 34 }, allocator));
        }

        [Theory]
        [InlineData(1033, true)]
        [InlineData(1036, false)]
        public void RawThumbnailHonorsPaddedRowsAndPhotoshopComponentOrder(int resourceId, bool bgr)
        {
            byte[] file = RawThumbnail(resourceId);
            PsdThumbnailImageDecoder decoder = new();
            MediaBufferAllocator allocator = new(128);
            using VideoFrame preview = decoder.Decode(file, new(), allocator);
            Assert.Equal(2, preview.Format.Width);
            Assert.Equal(2, preview.Format.Height);
            byte[] expected = bgr
                ? [3, 2, 1, 255, 6, 5, 4, 255, 9, 8, 7, 255, 12, 11, 10, 255]
                : [1, 2, 3, 255, 4, 5, 6, 255, 7, 8, 9, 255, 10, 11, 12, 255];
            Assert.Equal(expected, preview.Data.ToArray());
        }

        [Fact]
        public void MissingResourceDoesNotDecodeTheMergedImage()
        {
            byte[] file = RawThumbnail(999);
            MediaBufferAllocator allocator = new(128);
            PsdThumbnailImageDecoder decoder = new();
            NotSupportedException error = Assert.Throws<NotSupportedException>(() => decoder.Decode(file, new(), allocator));
            Assert.Contains("no embedded thumbnail", error.Message, StringComparison.Ordinal);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] RawThumbnail(int id)
        {
            const int fileHeader = 26, resourceHeader = 12, thumbnailHeader = 28, stride = 8, height = 2;
            const int resourceSize = resourceHeader + thumbnailHeader + stride * height;
            byte[] file = new byte[fileHeader + 8 + resourceSize + 6 + 3];
            "8BPS"u8.CopyTo(file);
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(12), 3);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(14), 1);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(18), 1);
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(22), 8);
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(24), 3);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(fileHeader + 4), resourceSize);
            Span<byte> resource = file.AsSpan(fileHeader + 8, resourceSize);
            "8BIM"u8.CopyTo(resource);
            BinaryPrimitives.WriteUInt16BigEndian(resource[4..], (ushort)id);
            BinaryPrimitives.WriteUInt32BigEndian(resource[8..], thumbnailHeader + stride * height);
            Span<byte> thumbnail = resource[resourceHeader..];
            BinaryPrimitives.WriteUInt32BigEndian(thumbnail[4..], 2);
            BinaryPrimitives.WriteUInt32BigEndian(thumbnail[8..], height);
            BinaryPrimitives.WriteUInt32BigEndian(thumbnail[12..], stride);
            BinaryPrimitives.WriteUInt32BigEndian(thumbnail[16..], stride * height);
            BinaryPrimitives.WriteUInt32BigEndian(thumbnail[20..], stride * height);
            BinaryPrimitives.WriteUInt16BigEndian(thumbnail[24..], 24);
            BinaryPrimitives.WriteUInt16BigEndian(thumbnail[26..], 1);
            ReadOnlySpan<byte> rgb = [1, 2, 3, 4, 5, 6, 200, 200, 7, 8, 9, 10, 11, 12, 200, 200];
            rgb.CopyTo(thumbnail[thumbnailHeader..]);
            return file;
        }
    }
}
