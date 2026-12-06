// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mpeg2FieldPictureTests
    {
        private static ReadOnlySpan<byte> PictureStart => [0, 0, 1, 0];
        private static string InputPath => Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", "mpeg2-field-pairs.m2v");

        [Fact]
        public async Task FieldPairsShareReferencesAndPreservePresentationCadence()
        {
            await using ShortReadSource source = new(await File.ReadAllBytesAsync(InputPath));
            await using VideoSession session = await CreateEngine().OpenVideoAsync(source, 0);
            using VideoFrame first = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal(VideoScanMode.TopFieldFirst, first.Format.ScanMode);
            Assert.Equal(VideoFramePresentation.Fields(VideoFieldParity.Top, 2, VideoSourceScan.Interlaced), first.Presentation);
            Assert.Equal(new MediaTimestamp(0, new(1, 25)), first.Timestamp);
            Assert.Equal(new MediaDuration(1, new(1, 25)), first.Duration);
            VerifyRows(first, [64, 91, 173], [64, 91, 173]);

            using VideoFrame second = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal(VideoScanMode.BottomFieldFirst, second.Format.ScanMode);
            Assert.Equal(VideoFramePresentation.Fields(VideoFieldParity.Bottom, 2, VideoSourceScan.Interlaced), second.Presentation);
            Assert.Equal(new MediaTimestamp(1, new(1, 25)), second.Timestamp);
            Assert.Equal(new MediaDuration(1, new(1, 25)), second.Duration);
            VerifyRows(second, [183, 145, 112], [101, 75, 191]);

            using VideoFrame repeated = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal(VideoScanMode.Progressive, repeated.Format.ScanMode);
            Assert.Equal(VideoFramePresentation.Fields(VideoFieldParity.Top, 3, VideoSourceScan.Progressive), repeated.Presentation);
            Assert.Equal(new MediaTimestamp(2, new(1, 25)), repeated.Timestamp);
            Assert.Equal(new MediaDuration(3, new(1, 50)), repeated.Duration);
            VerifyRows(repeated, [121, 80, 132], [121, 80, 132]);
            Assert.Null(await session.ReadFrameAsync());
        }

        [Fact]
        public async Task EndOfInputReleasesAnIncompleteFieldPair()
        {
            byte[] input = await File.ReadAllBytesAsync(InputPath);
            int first = input.AsSpan().IndexOf(PictureStart);
            int afterFirstCode = first + PictureStart.Length;
            int second = afterFirstCode + input.AsSpan(afterFirstCode).IndexOf(PictureStart);
            await using ShortReadSource source = new(input[..second]);
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using VideoSession session = await CreateEngine().OpenVideoAsync(source, allocator, new(), 0);
            await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadFrameAsync().AsTask());
            await session.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder().AddContainer(new Mpeg2ElementaryReaderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();

        private static void VerifyRows(VideoFrame frame, ReadOnlySpan<byte> top, ReadOnlySpan<byte> bottom)
        {
            Assert.Equal(VideoPixelFormat.Yuv420P8, frame.Format.PixelFormat);
            Assert.Equal(16, frame.Format.Width);
            Assert.Equal(32, frame.Format.Height);
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    byte expected = (row & 1) == 0 ? top[plane] : bottom[plane];
                    Assert.Equal(-1, frame.GetRow(plane, row).IndexOfAnyExcept(expected));
                }
            }
        }
    }
}
