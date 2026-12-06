// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers.MpegTs;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264ElementaryReaderTests
    {
        [Fact]
        public async Task ForwardOnlyAnnexBProbesAndDecodesWithoutContainerTimestamps()
        {
            string fixture = Path.Combine(AppContext.BaseDirectory, "Data", "H264", "intra8-modes");
            byte[] bytes = await File.ReadAllBytesAsync(fixture + ".h264");
            byte[] reference = await File.ReadAllBytesAsync(fixture + ".yuv");
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddContainer(new H264ElementaryReaderFactory())
                .AddStreamMetadataReader(new H264StreamMetadataReader())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();

            await using ShortReadSource probe = new(bytes);
            MediaInfo info = await engine.ProbeAsync(probe);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]);
            H264SequenceMetadata configuration = Assert.IsType<H264SequenceMetadata>(Assert.Single(metadata.Configurations));
            Assert.Equal(32, configuration.Width);
            Assert.Equal(32, configuration.Height);
            Assert.Equal(100, configuration.ProfileIdc);
            Assert.False(probe.IsDisposed);

            await using ShortReadSource source = new(bytes);
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            int offset = 0;
            int pictures = 0;
            while (await session.ReadFrameAsync() is VideoFrame frame)
            {
                using (frame)
                {
                    Assert.Null(frame.Timestamp);
                    Assert.Null(frame.Duration);
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int row = 0; row < frame.Planes[plane].Height; row++)
                        {
                            ReadOnlySpan<byte> actual = frame.GetRow(plane, row);
                            Assert.True(actual.SequenceEqual(reference.AsSpan(offset, actual.Length)));
                            offset += actual.Length;
                        }
                    }
                    pictures++;
                }
            }
            Assert.Equal(9, pictures);
            Assert.Equal(reference.Length, offset);
            Assert.False(source.IsDisposed);
        }
    }
}
