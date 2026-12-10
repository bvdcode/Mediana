// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Images.Heif;

namespace Mediana.Codecs.Raster.Tests
{
    public class AvifDecodeTests
    {
        [Fact]
        public async Task DecodesThePrimaryItemAndAppliesClockwiseRotation()
        {
            byte[] encoded = await ReadFixtureAsync("metadata-oriented-thumbnail.avif");
            byte[] upright = encoded.ToArray();
            int rotation = upright.AsSpan().IndexOf("irot"u8);
            Assert.True(rotation >= 0);
            Assert.Equal(3, upright[rotation + 4]);
            upright[rotation + 4] = 0;

            AvifImageDecoder decoder = new(SampleAspectRatio.Square);
            Assert.True(decoder.CanDecode(encoded));
            Assert.False(new HeicImageDecoder(SampleAspectRatio.Square).CanDecode(encoded));
            MediaBufferAllocator allocator = new(8_000_000);
            using (VideoFrame source = await decoder.DecodeAsync(upright, new(), allocator))
            using (VideoFrame rotated = await decoder.DecodeAsync(encoded, new(), allocator))
            {
                Assert.Equal(37, source.Format.Width);
                Assert.Equal(29, source.Format.Height);
                Assert.Equal(29, rotated.Format.Width);
                Assert.Equal(37, rotated.Format.Height);
                Assert.Equal(VideoPixelFormat.Rgba32, rotated.Format.PixelFormat);
                Assert.Equal(source.Data.Length + rotated.Data.Length, allocator.AllocatedBytes);
                for (int y = 0; y < source.Format.Height; y++)
                {
                    ReadOnlySpan<byte> row = source.GetRow(0, y);
                    int xAfterRotation = rotated.Format.Width - 1 - y;
                    for (int x = 0; x < source.Format.Width; x++)
                    {
                        Assert.True(row.Slice(x * 4, 4).SequenceEqual(rotated.GetRow(0, x).Slice(xAfterRotation * 4, 4)));
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RejectsExcessPixelsAndHonorsCancellationWithoutLeasingStorage()
        {
            byte[] encoded = await ReadFixtureAsync("metadata-reference.avif");
            MediaBufferAllocator allocator = new(8_000_000);
            AvifImageDecoder decoder = new(SampleAspectRatio.Square);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await decoder.DecodeAsync(encoded, new() { MaximumPixels = 100 }, allocator));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await decoder.DecodeAsync(encoded, new(), allocator, new(true)));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static Task<byte[]> ReadFixtureAsync(string name) =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", name));
    }
}
