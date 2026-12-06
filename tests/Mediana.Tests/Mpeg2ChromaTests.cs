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
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory())
                .AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();
            string folder = Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");
            await using IByteSource source = elementary
                ? new ShortReadSource(await File.ReadAllBytesAsync(Path.Combine(folder, "mpeg2-422.m2v")))
                : new RandomAccessStreamByteSource(File.OpenRead(Path.Combine(folder, "mpeg2-422.ts")));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            MediaTimestamp origin = elementary ? new(0, new(1, 25)) : new(129600, new(1, 90000));
            await VerifyFramesAsync(session, Path.Combine(folder, "mpeg2-422.yuv.gz"),
                64 * 48 * 2, origin, elementary ? 1 : 3600, VideoScanMode.Progressive);
        }

        [Fact]
        public async Task Interlaced422FramePicturesPreserveBothFieldsAndNativeChroma()
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mpeg2ElementaryReaderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();
            string folder = Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(folder, "mpeg2-422-interlaced.m2v")));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            await VerifyFramesAsync(session, Path.Combine(folder, "mpeg2-422-interlaced.yuv.gz"),
                96 * 64 * 2, new(0, new(1, 25)), 1, VideoScanMode.TopFieldFirst);
        }

        private static async Task VerifyFramesAsync(VideoSession session, string referencePath, int frameBytes,
            MediaTimestamp origin, int frameTicks, VideoScanMode scanMode)
        {
            const int FrameCount = 8;
            await using FileStream reference = File.OpenRead(referencePath);
            await using GZipStream pixels = new(reference, CompressionMode.Decompress);
            byte[] expected = new byte[frameBytes];
            for (int index = 0; index < FrameCount; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(VideoPixelFormat.Yuv422P8, frame.Format.PixelFormat);
                Assert.Equal(scanMode, frame.Format.ScanMode);
                Assert.Equal(new MediaTimestamp(origin.Value + index * frameTicks, origin.TimeBase), frame.Timestamp);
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
