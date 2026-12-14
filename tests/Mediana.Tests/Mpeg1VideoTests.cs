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
    public class Mpeg1VideoTests
    {
        private const int Width = 64;
        private const int Height = 48;
        private const int FrameCount = 30;
        private const int FrameBytes = Width * Height * 3 / 2;
        private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Data", "Mpeg1Video");
        private static TimeBase Clock => new(1, 25);

        [Theory]
        [InlineData("m1v")]
        [InlineData("mpg")]
        [InlineData("ts")]
        public async Task ProbeReportsNativePixelFormatAndSampling(string extension)
        {
            await using IByteSource input = await OpenFixtureAsync(extension);
            MediaInfo info = await CreateEngine().ProbeAsync(input);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[0]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal(Width, configuration.Width);
            Assert.Equal(Height, configuration.Height);
            Assert.Equal(VideoPixelFormat.Yuv420P8, configuration.PixelFormat);
            Assert.Equal(ChromaLocation.Center, configuration.Color.ChromaLocation);
            Assert.Equal(ColorRange.Limited, configuration.Color.Range);
        }

        [Theory]
        [InlineData("m1v", 0)]
        [InlineData("mpg", 48600)]
        [InlineData("ts", 129600)]
        public async Task DecodesEveryReferenceFrameInPresentationOrder(string extension, long firstTimestamp)
        {
            byte[] reference = await LoadReferenceAsync();
            await using IByteSource input = await OpenFixtureAsync(extension);
            await using VideoSession session = await CreateEngine().OpenVideoAsync(input);
            Assert.Equal("mpeg1video", session.Stream.CodecId);

            MediaTimestamp first = new(firstTimestamp, new(1, 90000));
            int offset = 0;
            for (int index = 0; index < FrameCount; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                MediaTimestamp time = Assert.IsType<MediaTimestamp>(frame.Timestamp);
                Assert.Equal(first.Value + index * 3600, time.Rescale(first.TimeBase, TimestampRounding.NearestEven).Value);
                Assert.Equal(new MediaDuration(1, Clock), frame.Duration);
                Assert.Equal(new SampleAspectRatio(1, 1), frame.Format.SampleAspectRatio);
                Assert.Equal(ChromaLocation.Center, frame.Format.GetColorInterpretation().ChromaLocation);
                CheckFrame(frame, reference.AsSpan(offset, FrameBytes));
                offset += FrameBytes;
            }

            Assert.Null(await session.ReadFrameAsync());
        }

        [Theory]
        [InlineData("m1v", 0)]
        [InlineData("mpg", 48600)]
        [InlineData("ts", 129600)]
        public async Task SelectsFrameAtOrAfterTargetTime(string extension, long firstTimestamp)
        {
            const int FrameIndex = 25;
            byte[] reference = await LoadReferenceAsync();
            await using IByteSource input = await OpenFixtureAsync(extension);
            await using VideoSession session = await CreateEngine().OpenVideoAsync(input);
            MediaTimestamp target = new(firstTimestamp + 90000, new(1, 90000));
            using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAtOrAfterAsync(target));
            MediaTimestamp time = Assert.IsType<MediaTimestamp>(frame.Timestamp);
            Assert.Equal(target.Value, time.Rescale(target.TimeBase, TimestampRounding.NearestEven).Value);
            CheckFrame(frame, reference.AsSpan(FrameIndex * FrameBytes, FrameBytes));
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddContainer(new Mpeg1ElementaryReaderFactory())
            .AddContainer(new Mpeg2ElementaryReaderFactory())
            .AddContainer(new MpegPsReaderFactory())
            .AddContainer(new MpegTsReaderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory())
            .Build();

        private static async Task<IByteSource> OpenFixtureAsync(string extension)
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Fixture, $"ipb.{extension}"));
            return extension == "m1v" ? new ShortReadSource(data) : new TrackingRandomAccessSource(data, maxRead: 37);
        }

        private static async Task<byte[]> LoadReferenceAsync()
        {
            byte[] reference = new byte[FrameCount * FrameBytes];
            await using FileStream file = File.OpenRead(Path.Combine(Fixture, "ipb.yuv.gz"));
            await using GZipStream decompressor = new(file, CompressionMode.Decompress);
            await decompressor.ReadExactlyAsync(reference);
            Assert.Equal(-1, decompressor.ReadByte());
            return reference;
        }

        private static void CheckFrame(VideoFrame frame, ReadOnlySpan<byte> expected)
        {
            Assert.Equal(Width, frame.Format.Width);
            Assert.Equal(Height, frame.Format.Height);
            Assert.Equal(VideoPixelFormat.Yuv420P8, frame.Format.PixelFormat);
            int maxError = 0;
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int y = 0; y < frame.Planes[plane].Height; y++)
                {
                    ReadOnlySpan<byte> row = frame.GetRow(plane, y);
                    for (int x = 0; x < row.Length; x++)
                    {
                        maxError = Math.Max(maxError, Math.Abs(row[x] - expected[x]));
                    }
                    expected = expected[row.Length..];
                }
            }
            Assert.True(expected.IsEmpty);
            Assert.InRange(maxError, 0, 2);
        }
    }
}
