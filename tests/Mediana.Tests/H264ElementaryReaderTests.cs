// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats.Video;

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

        [Theory]
        [InlineData("67F4100A9073977A6E02020004", PlanarColorModel.Gbr)]
        [InlineData("67F4100A9073977A6E02020204", PlanarColorModel.Yuv)]
        public async Task FourteenBitAnnexBPreservesNativeSamples(string sps, PlanarColorModel colorModel)
        {
            ushort[] samples = [0, 8192, 16383];
            using H264BitWriter sliceWriter = new(new MediaBufferAllocator(4096), 4096, 0x65);
            sliceWriter.WriteBits(0b101110000100100001101000, 24); // IDR I-slice header, I_PCM and alignment.
            foreach (ushort sample in samples)
            {
                for (int index = 0; index < 16 * 16; index++)
                {
                    sliceWriter.WriteBits(sample, 14);
                }
            }
            using MediaBuffer slice = sliceWriter.Finish();
            byte[] start = [0, 0, 0, 1];
            byte[] pps = [0x68, 0xce, 0x38, 0x80];
            byte[] annexB = [.. start, .. Convert.FromHexString(sps), .. start, .. pps, .. start, .. slice.Memory.Span];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new H264ElementaryReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();

            await using ShortReadSource source = new(annexB);
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            PlanarVideoPixelFormat format = Assert.IsType<PlanarVideoPixelFormat>(frame.Format.PixelFormat);
            Assert.Equal(colorModel, format.ColorModel);
            Assert.Equal(14, format.BitDepth);
            Assert.Equal(3, frame.Planes.Count);
            Assert.Equal(16, frame.Format.Width);
            Assert.Equal(16, frame.Format.Height);
            for (int plane = 0; plane < samples.Length; plane++)
            {
                for (int row = 0; row < frame.Format.Height; row++)
                {
                    ReadOnlySpan<ushort> actual = MemoryMarshal.Cast<byte, ushort>(frame.GetRow(plane, row));
                    Assert.Equal(16, actual.Length);
                    Assert.False(actual.ContainsAnyExcept(samples[plane]));
                }
            }
            Assert.Null(await session.ReadFrameAsync());
        }
    }
}
