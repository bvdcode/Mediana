// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class H264VideoPlannerTests
    {
        [Theory]
        [InlineData(5472, 3648, 12, 1920, 1080, 1620, 1080)]
        [InlineData(1920, 1080, 30, 1920, 1080, 1920, 1080)]
        [InlineData(1920, 1080, 60, 1920, 1080, 1360, 764)]
        [InlineData(1080, 1920, 60, 1080, 1920, 766, 1360)]
        [InlineData(3840, 2160, 12, 3840, 2160, 1920, 1080)]
        [InlineData(8192, 256, 12, 8192, 256, 4096, 128)]
        [InlineData(640, 360, 24, 1920, 1080, 640, 360)]
        public void PlansAnEncoderSizeAndPreservesDisplayAspect(int width, int height, int fps, int maximumWidth, int maximumHeight,
            int expectedWidth, int expectedHeight)
        {
            MediaBufferAllocator allocator = new(long.MaxValue);
            VideoFormat input = new(width, height, VideoPixelFormat.Yuv420P8,
                new() { Range = ColorRange.Limited, ChromaLocation = ChromaLocation.Left }, new(4, 3));
            H264VideoPlan plan = H264VideoPlanner.Plan(input, new(fps, 1), maximumWidth, maximumHeight);
            Assert.True(plan.IsSupported, plan.UnsupportedReason);
            Assert.Equal((expectedWidth, expectedHeight), (plan.Width, plan.Height));
            using VideoPreparation prepared = new(input, VideoDisplayMatrix.Identity, allocator,
                new() { MaximumWidth = plan.MaximumWidth, MaximumHeight = plan.MaximumHeight });
            Assert.Equal((plan.Width, plan.Height, plan.SampleAspectRatio),
                (prepared.OutputFormat.Width, prepared.OutputFormat.Height, prepared.OutputFormat.SampleAspectRatio));
            SampleAspectRatio aspect = Assert.IsType<SampleAspectRatio>(plan.SampleAspectRatio);
            Assert.Equal((long)plan.Width * aspect.Numerator * height * 3, (long)width * 4 * plan.Height * aspect.Denominator);
            using H264Encoder encoder = H264Encoder.Create(prepared.OutputFormat, new(1, fps), allocator);
        }

        [Fact]
        public void EvaluatesExactRatesAndReportsUnavailableProfiles()
        {
            VideoFormat input = new(1920, 1080, VideoPixelFormat.Yuv420P8);
            Int128 scale = Int128.MaxValue / 30;
            H264VideoPlan fractional = H264VideoPlanner.Plan(input, new(30 * scale - 1, scale));
            H264VideoPlan tooFast = H264VideoPlanner.Plan(input, new(173, 1));
            H264VideoPlan tooSmall = H264VideoPlanner.Plan(input, new(30, 1), maximumHeight: 1);
            Assert.Equal((1920, 1080), (fractional.Width, fractional.Height));
            Assert.False(tooFast.IsSupported);
            Assert.Contains("frame rate", tooFast.UnsupportedReason);
            Assert.False(tooSmall.IsSupported);
            Assert.Contains("bounds", tooSmall.UnsupportedReason);
        }
    }
}
