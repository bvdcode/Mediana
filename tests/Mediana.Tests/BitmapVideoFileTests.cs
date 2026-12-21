// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.MpegTs;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Processing;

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

        [Theory]
        [InlineData("ffvhuff-gray16le", false)]
        [InlineData("ffvhuff-yuva420p10le", false)]
        [InlineData("ffvhuff-gbrap-alpha", true)]
        [InlineData("huffyuv-alpha", true)]
        [InlineData("lagarith-alpha", true)]
        [InlineData("utvideo-alpha", true)]
        public async Task FrameAndHlsRespectTheSelectedBackground(string name, bool transparent)
        {
            await using FileStream source = Open(name);
            using MemoryStream image = new();
            VisualExportResult preview = await MediaFile.ExtractFrameAsync(source, image, TimeSpan.FromMilliseconds(200));
            Assert.Equal(1, preview.Frames);
            Assert.Equal(image.Length, preview.BytesWritten);

            MediaHlsOptions options = new() { VideoQuantizer = 20, BufferBudgetBytes = 16 * 1024 * 1024 };
            byte[] black = await WriteAsync(source, options);
            byte[] white = await WriteAsync(source, options with { BackgroundColor = new VideoBackgroundColor(255, 255, 255) });
            Assert.Equal(transparent, !black.AsSpan().SequenceEqual(white));
            Assert.Equal(0, source.Position);

            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory()).Build();
            await using ReadOnlyMemoryByteSource transport = new(white);
            await using VideoSession video = await engine.OpenVideoAsync(transport);
            for (int i = 0; i < 3; i++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                Assert.Equal((preview.Width, preview.Height), (frame.Format.Width, frame.Format.Height));
                Assert.Equal(new MediaTimestamp(5 + i, new(1, 5)), frame.Timestamp);
            }
            Assert.Null(await video.ReadFrameAsync());
        }

        private static async Task<byte[]> WriteAsync(Stream input, MediaHlsOptions options)
        {
            using MemoryStream segment = new();
            MediaHlsSession session = await MediaFile.OpenHlsAsync(input, options);
            await using (session)
            {
                Assert.False(session.Plan.CopiesVideo);
                Assert.Equal(1, session.SegmentCount);
                await session.WriteSegmentAsync(0, segment);
            }
            Assert.Equal(0, session.AllocatedBufferBytes);
            return segment.ToArray();
        }
    }
}
