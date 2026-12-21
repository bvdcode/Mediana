// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;

namespace Mediana.Tests
{
    public class BitmapVideoFileTests
    {
        private static FileStream Open(string name) =>
            File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", name + ".avi"));

        [Theory]
        [InlineData("ffvhuff-gbrap-alpha", 32, 24, 8, VideoChromaSampling.Sampling444)]
        [InlineData("ffvhuff-gray16le", 32, 24, 16, VideoChromaSampling.Monochrome)]
        [InlineData("ffvhuff-rgb24", 32, 24, 8, VideoChromaSampling.Sampling444)]
        [InlineData("ffvhuff-yuva420p10le", 32, 24, 10, VideoChromaSampling.Sampling420)]
        [InlineData("huffyuv-alpha", 32, 24, 8, VideoChromaSampling.Sampling444)]
        [InlineData("huffyuv-rgb", 32, 24, 8, VideoChromaSampling.Sampling444)]
        [InlineData("lagarith-alpha", 18, 12, 8, VideoChromaSampling.Sampling444)]
        [InlineData("lagarith-yuy2", 18, 12, 8, VideoChromaSampling.Sampling422)]
        [InlineData("utvideo-alpha", 32, 24, 8, VideoChromaSampling.Sampling444)]
        [InlineData("utvideo-median", 34, 26, 8, VideoChromaSampling.Sampling420)]
        public async Task ProbeDescribesTheOpeningPicture(string name, int width, int height, int depth, VideoChromaSampling sampling)
        {
            await using FileStream source = Open(name);
            MediaInfo info = await MediaFile.ProbeAsync(source);
            int index = Assert.Single(info.Streams).StreamIndex;
            VideoStreamMetadata video = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[index]);
            VideoStreamConfiguration config = Assert.Single(video.Configurations);
            Assert.Equal((width, height, depth, sampling), (config.Width, config.Height, config.LumaBitDepth, config.ChromaSampling));
            Assert.NotNull(config.PixelFormat);
            Assert.Equal(0, source.Position);
        }
    }
}
