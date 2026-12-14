// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Jpeg;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class JpegStorageTests
    {
        [Fact]
        public async Task ReusedStorageCannotAffectDecodedComponentsOrTheirPadding()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data", "Jpeg");
            JpegDecodeOptions options = new() { ContainerColorSpace = JpegColorSpace.YCbCr };
            using CountingMemoryPool clean = new(0);
            using CountingMemoryPool dirty = new(0xa5);
            MediaBufferAllocator first = new(long.MaxValue, clean);
            MediaBufferAllocator second = new(long.MaxValue, dirty);
            foreach (string file in Directory.EnumerateFiles(root, "*.jpg", SearchOption.AllDirectories))
            {
                byte[] encoded = await File.ReadAllBytesAsync(file);
                for (int scale = 1; scale <= 8; scale *= 2)
                {
                    using JpegDocument original = new(encoded, options, null, null, default, scale);
                    using JpegDocument reused = new(encoded, options, null, null, default, scale);
                    original.Read(first);
                    reused.Read(second);
                    for (int plane = 0; plane < original.Components.Count; plane++)
                    {
                        Assert.True(original.Components[plane].Samples.Span.SequenceEqual(reused.Components[plane].Samples.Span),
                            $"{Path.GetFileName(file)} at 1/{scale}, plane {plane}");
                    }
                    if (original.Lossless) { break; }
                }
            }
            Assert.Equal(0, first.AllocatedBytes);
            Assert.Equal(0, second.AllocatedBytes);
        }

        [Fact]
        public async Task SequentialAndProgressiveComponentsRetainOneSampleRentalPerImage()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data", "Jpeg");
            foreach (string file in Directory.EnumerateFiles(root, "*.jpg"))
            {
                byte[] encoded = await File.ReadAllBytesAsync(file);
                using CountingMemoryPool pool = new();
                MediaBufferAllocator allocator = new(8 * 1024 * 1024, pool);
                using (JpegImage image = JpegDecoder.DecodeComponents(encoded, allocator))
                {
                    Assert.Equal(1, pool.Rentals - pool.Returns);
                    Assert.True(allocator.AllocatedBytes >= image.Width * image.Height);
                    byte[] first = new byte[image.Width * image.Height * 4];
                    byte[] second = new byte[first.Length];
                    JpegColorSpace color = image.AdobeColorTransform switch
                    {
                        0 => JpegColorSpace.Rgb,
                        null or 1 => JpegColorSpace.YCbCr,
                        _ => throw new InvalidDataException("Unexpected JPEG corpus component transform.")
                    };
                    image.WriteRgbaTo(first, color);
                    encoded.AsSpan().Clear();
                    image.WriteRgbaTo(second, color);
                    Assert.Equal(first, second);
                }
                Assert.Equal(pool.Rentals, pool.Returns);
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }
    }
}
