// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class MonochromePreparationTests
    {
        [Fact]
        public void Gray16PreservesNeutralChromaAndRoundsOnlyAtTheRequestedPrecision()
        {
            MediaBufferAllocator allocator = new(4096);
            int[] samples = [0, 0x7fff, 0x8000, 0xffff];
            using (VideoFrame input = PlanarSrgbTests.Create(new(4, 2, VideoPixelFormat.Gray16), allocator,
                (_, x, _) => samples[x]))
            using (VideoPreparation original = new(input.Format, VideoDisplayMatrix.Identity, allocator))
            using (VideoFrame full = original.Apply(input))
            using (VideoPreparation reduced = new(input.Format, VideoDisplayMatrix.Identity, allocator,
                new() { OutputPixelFormat = VideoPixelFormat.Yuv420P8 }))
            using (VideoFrame frame = reduced.Apply(input))
            {
                Assert.Equal(ColorRange.Full, frame.Format.Color.Range);
                Assert.Equal(VideoPixelFormat.Yuv420P16, full.Format.PixelFormat);
                Assert.Equal(input.GetRow(0, 0).ToArray(), full.GetRow(0, 0).ToArray());
                Assert.Equal(new byte[] { 0, 128, 128, 255 }, frame.GetRow(0, 0).ToArray());
                for (int plane = 1; plane <= 2; plane++)
                {
                    Assert.Equal(new ushort[] { 32768, 32768 }, MemoryMarshal.Cast<byte, ushort>(full.GetRow(plane, 0)).ToArray());
                    Assert.Equal(new byte[] { 128, 128 }, frame.GetRow(plane, 0).ToArray());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
