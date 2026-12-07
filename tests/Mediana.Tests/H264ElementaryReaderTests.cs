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
        [InlineData("676E000AA48BBD3701010102", PlanarColorModel.Yuv, 9, 8, 8)]
        [InlineData("677A000AB48BBD3701010102", PlanarColorModel.Yuv, 9, 8, 16)]
        [InlineData("67F4000A909177A6E020202040", PlanarColorModel.Yuv, 9, 16, 16)]
        [InlineData("67F4000A909177A6E020200040", PlanarColorModel.Gbr, 9, 16, 16)]
        [InlineData("67F4100A9073977A6E02020004", PlanarColorModel.Gbr, 14, 16, 16)]
        [InlineData("67F4100A9073977A6E02020204", PlanarColorModel.Yuv, 14, 16, 16)]
        public async Task HighPrecisionAnnexBPreservesNativeSamples(string sps, PlanarColorModel colorModel,
            int bitDepth, int chromaWidth, int chromaHeight)
        {
            ushort[] samples = [0, (ushort)(1 << (bitDepth - 1)), (ushort)((1 << bitDepth) - 1)];
            int[] widths = [16, chromaWidth, chromaWidth];
            int[] heights = [16, chromaHeight, chromaHeight];
            using H264BitWriter sliceWriter = new(new MediaBufferAllocator(4096), 4096, 0x65);
            sliceWriter.WriteBits(0b101110000100100001101000, 24); // IDR I-slice header, I_PCM and alignment.
            for (int plane = 0; plane < samples.Length; plane++)
            {
                int sampleCount = widths[plane] * heights[plane];
                for (int index = 0; index < sampleCount; index++)
                {
                    sliceWriter.WriteBits(samples[plane], bitDepth);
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
            Assert.Equal(bitDepth, format.BitDepth);
            Assert.Equal(3, frame.Planes.Count);
            Assert.Equal(16, frame.Format.Width);
            Assert.Equal(16, frame.Format.Height);
            for (int plane = 0; plane < samples.Length; plane++)
            {
                Assert.Equal(heights[plane], frame.Planes[plane].Height);
                for (int row = 0; row < heights[plane]; row++)
                {
                    ReadOnlySpan<ushort> actual = MemoryMarshal.Cast<byte, ushort>(frame.GetRow(plane, row));
                    Assert.Equal(widths[plane], actual.Length);
                    Assert.False(actual.ContainsAnyExcept(samples[plane]));
                }
            }
            Assert.Null(await session.ReadFrameAsync());
        }
    }
}
