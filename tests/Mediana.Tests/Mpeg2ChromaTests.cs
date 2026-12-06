// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mpeg2ChromaTests
    {
        [Fact]
        public async Task ElementaryProbeReportsOpeningProfileWithoutDecoding()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", "mpeg2-422.m2v");
            byte[] bytes = await File.ReadAllBytesAsync(path);
            Mpeg2ElementaryReaderFactory factory = new();
            Assert.False(factory.CanRead(bytes.AsSpan(0, 12)));
            Assert.True(factory.CanRead(bytes));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(factory).Build();
            await using ShortReadSource source = new(bytes);
            MediaInfo result = await engine.ProbeAsync(source);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(result.StreamMetadata[0]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(VideoPixelFormat.Yuv422P8, configuration.PixelFormat);
            Assert.Equal("4:2:2", configuration.CodecProfile?.Name);
            Assert.False(source.IsDisposed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Progressive422DecodesAllPlanesInPresentationOrder(bool elementary)
        {
            const int Width = 64, Height = 48, FrameCount = 8;
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory())
                .AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();
            string folder = Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");
            await using IByteSource source = elementary
                ? new ShortReadSource(await File.ReadAllBytesAsync(Path.Combine(folder, "mpeg2-422.m2v")))
                : new RandomAccessStreamByteSource(File.OpenRead(Path.Combine(folder, "mpeg2-422.ts")));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            await using FileStream reference = File.OpenRead(Path.Combine(folder, "mpeg2-422.yuv.gz"));
            await using GZipStream pixels = new(reference, CompressionMode.Decompress);
            byte[] expected = new byte[Width * Height * 2];
            for (int index = 0; index < FrameCount; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(VideoPixelFormat.Yuv422P8, frame.Format.PixelFormat);
                MediaTimestamp expectedTime = elementary ? new(index, new(1, 25)) : new(129600 + index * 3600, new(1, 90000));
                Assert.Equal(expectedTime, frame.Timestamp);
                await pixels.ReadExactlyAsync(expected);
                Assert.InRange(MaximumSampleError(frame, expected), 0, 3);
            }
            Assert.Null(await session.ReadFrameAsync());
            Assert.Equal(0, await pixels.ReadAsync(expected.AsMemory(0, 1)));
        }

        private static int MaximumSampleError(VideoFrame frame, ReadOnlySpan<byte> reference)
        {
            int offset = 0;
            int maximum = 0;
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                Assert.Equal(frame.Format.Height, frame.Planes[plane].Height);
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    ReadOnlySpan<byte> values = frame.GetRow(plane, row);
                    foreach (byte value in values)
                    {
                        maximum = Math.Max(maximum, Math.Abs(value - reference[offset++]));
                    }
                }
            }
            Assert.Equal(reference.Length, offset);
            return maximum;
        }
    }
}
