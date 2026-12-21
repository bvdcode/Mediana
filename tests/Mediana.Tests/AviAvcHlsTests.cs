// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using System.Security.Cryptography;
using Mediana.Codecs.H264;
using Mediana.Codecs.Png;
using Mediana.Containers;
using Mediana.Containers.Avi;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.IO;
using Mediana.Processing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class AviAvcHlsTests
    {
        private const int FramesPerWindow = 16;
        private const int Width = 64;
        private const int Height = 48;
        private const int PictureBytes = Width * Height * 3 / 2;
        private static TimeBase Clock { get; } = new(1, 12);
        private static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, "Data", "Avi");

        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        public async Task IndependentTransportSegmentsRecoverEveryOriginalPicture(string name)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            byte[] reference = await ReadReferenceAsync();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(Directory, name)));
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                HlsVodPlan plan = await HlsVodPlanner.CreateAsync(reader, allocator, new()
                {
                    Planning = new() { TargetDuration = new(12, Clock) }
                });
                Assert.Equal(4, plan.Segments.Count);
                foreach (int number in new[] { 3, 0, 2, 1 })
                {
                    using MemoryStream output = new();
                    await plan.WriteSegmentAsync(number, output);
                    await using ReadOnlyMemoryByteSource bytes = new(output.ToArray());
                    await using VideoSession decoded = await engine.OpenVideoAsync(bytes, allocator, new(), streamIndex: null);
                    for (int i = 0; i < 12; i++)
                    {
                        using VideoFrame frame = Assert.IsType<VideoFrame>(await decoded.ReadFrameAsync());
                        Assert.Equal(0, PictureError(frame, reference, number * 12 + i));
                    }
                    Assert.Null(await decoded.ReadFrameAsync());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task PlanningAnAvcRenditionNeedsLessThanOneDecodedPicture()
        {
            await using FileStream source = File.OpenRead(Path.Combine(Directory, "h264-5472x3648.avi"));
            MediaHlsOptions options = new()
            {
                MaximumWidth = 1920,
                MaximumHeight = 1080,
                BufferBudgetBytes = 2 * 1024 * 1024
            };
            MediaHlsSession session = await MediaFile.OpenHlsAsync(source, options);
            await using (session)
            {
                Assert.False(session.Plan.CopiesVideo);
                Assert.Equal(1, session.SegmentCount);
                VideoFormat format = Assert.IsType<VideoFormat>(session.VideoStream.VideoFormat);
                Assert.Equal((5472, 3648), (format.Width, format.Height));
                Assert.InRange(session.AllocatedBufferBytes, 1, options.BufferBudgetBytes);
            }
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

        [Fact]
        public async Task LargeAviProducesAnHlsSegmentAtThePlannedSize()
        {
            MediaBufferAllocator allocator = new(long.MaxValue);
            H264AnnexBDecoderFactory annexB = new();
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new AviReaderFactory())
                .AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(annexB)
                .AddVideoDecoder(new H264DecoderFactory())
                .Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(Directory, "h264-5472x3648.avi")));
            VideoFormat format;
            await using (VideoSession input = await engine.OpenVideoAsync(source))
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await input.ReadFrameAsync());
                format = frame.Format;
            }
            H264VideoPlan plan = H264VideoPlanner.Plan(format, new(12, 1), 1920, 1080);
            Assert.True(plan.IsSupported, plan.UnsupportedReason);
            Assert.Equal((1620, 1080), (plan.Width, plan.Height));

            await using AviReader reader = await AviReader.OpenAsync(source, allocator);
            ContainerPacketTiming keyFrameTiming = reader.GetPacketTiming(0, 0);
            Assert.Equal(keyFrameTiming.PresentationTime, keyFrameTiming.DecodeTime);
            await using AvcHlsTranscodeSession hls = AvcHlsTranscodeSession.Create(reader, 0, annexB, format, new MediaDuration(1, Clock),
                allocator, preparation: new()
                {
                    MaximumWidth = plan.MaximumWidth,
                    MaximumHeight = plan.MaximumHeight,
                    ColorResolver = VideoColorPolicy.ResolveForEncoding
                });
            using MemoryStream output = new();
            await hls.WriteInitializationAsync(output);
            HlsMediaSegment segment = await hls.WriteSegmentAsync(0, output, overlapVideoPreparation: false, CancellationToken.None);
            Assert.Equal(new MediaDuration(1, Clock), segment.Duration);
            output.Position = 0;
            await using RandomAccessStreamByteSource encoded = new(output);
            await using VideoSession decoded = await engine.OpenVideoAsync(encoded);
            using VideoFrame picture = Assert.IsType<VideoFrame>(await decoded.ReadFrameAsync());
            Assert.Equal((plan.Width, plan.Height), (picture.Format.Width, picture.Format.Height));
            Assert.Null(await decoded.ReadFrameAsync());
        }

        [Fact]
        public async Task DefaultSessionDecodesLargeAvcPictureAndHonorsAnExplicitPixelBudget()
        {
            string input = Path.Combine(Directory, "h264-5472x3648.avi");
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            await using (VideoSession session = await engine.OpenVideoAsync(source))
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal((5472, 3648), (frame.Format.Width, frame.Format.Height));
                Assert.Equal(VideoPixelFormat.Yuv420P8, frame.Format.PixelFormat);
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int plane = 0; plane < frame.Planes.Count; plane++)
                {
                    for (int row = 0; row < frame.Planes[plane].Height; row++)
                    {
                        hash.AppendData(frame.GetRow(plane, row));
                    }
                }
                byte[] expected = Convert.FromHexString("411f5fb7d3ac683111e847f3ddb6fc27de63497eaa6935a54e82b473abe73576");
                Assert.Equal(expected, hash.GetHashAndReset());
                Assert.Null(await session.ReadFrameAsync());
            }

            MediaEngine bounded = new MediaEngineBuilder()
                .AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory(new() { MaxPicturePixels = 4096 * 4096 }))
                .Build();
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(async () =>
            {
                await using VideoSession session = await bounded.OpenVideoAsync(source);
                using VideoFrame? frame = await session.ReadFrameAsync();
            });
            Assert.Contains("pixel limit", error.Message);
        }

        [Theory]
        [InlineData("h264-annexb.avi")]
        [InlineData("h264-avcc.avi")]
        public async Task OpeningReadsNearbyAvcHeadersTogether(string file)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Directory, file));
            int movie = input.AsSpan().IndexOf("movi"u8) + 4;
            int index = movie + input.AsSpan(movie).IndexOf("idx1"u8);
            await using TrackingRandomAccessSource source = new(input);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                Assert.Equal(48, reader.GetPacketCount(0));
                Assert.InRange(source.Reads.Count(read => read.Offset >= movie && read.Offset < index), 1, 4);
                Assert.Equal(new MediaTimestamp(12, Clock), reader.GetPacketTiming(0, 12).PresentationTime);
                Assert.True(reader.GetPacketTiming(0, 12).IsKeyFrame);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("h264-annexb.avi", "avc.annex-b")]
        [InlineData("h264-avcc.avi", "avc.length-prefixed")]
        public async Task ReorderedAviPlansSeeksAndTranscodesIndependentWindows(string file, string framing)
        {
            H264AnnexBDecoderFactory annexB = new();
            H264DecoderFactory avc = new();
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new AviReaderFactory())
                .AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(annexB)
                .AddVideoDecoder(avc)
                .Build();

            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Directory, file));
            byte[] reference = await ReadReferenceAsync();
            await using TrackingRandomAccessSource source = new(input, 93);
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            MediaDuration target = new(FramesPerWindow, Clock);

            await using (ContainerSession container = await engine.OpenContainerAsync(source, allocator, new()))
            {
                EncodedStreamInfo stream = Assert.Single(container.Streams);
                using VideoSegmentPlan plan = container.PlanVideoSegments(stream.StreamIndex, target, allocator);
                Assert.Equal("h264", stream.CodecId);
                Assert.Equal(framing, stream.Format.PacketFraming);
                Assert.Equal(EncodedPacketBoundary.AccessUnit, stream.Format.Boundary);
                Assert.NotNull(new H264StreamMetadataReader().Read(stream));
                Assert.Equal(3, plan.Count);
                for (int number = 0; number < plan.Count; number++)
                {
                    Assert.Equal(new MediaTimestamp(number * FramesPerWindow, Clock), plan[number].Start);
                    Assert.Equal(new MediaTimestamp((number + 1) * FramesPerWindow, Clock), plan[number].End);
                }
            }

            const int PreviewIndex = 14;
            VisualOpenOptions preview = new() { Request = new() { Time = new(PreviewIndex, Clock) } };
            using MemoryStream png = new();
            VisualExportResult result = await engine.ExportPreviewAsync(source, png, new PngImageEncoder(), allocator, new() { Input = preview });
            Assert.Equal(new MediaTimestamp(PreviewIndex, Clock), result.FirstTimestamp);
            Assert.Equal((Width, Height), (result.Width, result.Height));
            Assert.True(png.Length > 0);

            VideoFormat format;
            await using (VisualSession visual = await engine.OpenVisualAsync(source, allocator, preview))
            {
                using VideoFrame picture = Assert.IsType<VideoFrame>(await visual.ReadFrameAsync());
                Assert.Equal(new MediaTimestamp(PreviewIndex, Clock), picture.Timestamp);
                Assert.Equal(0L, PictureError(picture, reference, PreviewIndex));
                format = picture.Format;
            }

            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                VideoFormat opening = Assert.IsType<VideoFormat>(reader.Streams[0].VideoFormat);
                Assert.Equal((format.Width, format.Height, format.ScanMode), (opening.Width, opening.Height, opening.ScanMode));
                Assert.Equal(format.PixelFormat, opening.PixelFormat);
                Assert.Equal(format.Color, opening.Color);
                Assert.Equal(format.SampleAspectRatio, opening.SampleAspectRatio);
                Assert.Equal(48, reader.GetPacketCount(0));
                int keyFrames = 0;
                bool reordered = false;
                for (long index = 0; index < reader.GetPacketCount(0); index++)
                {
                    ContainerPacketTiming timing = reader.GetPacketTiming(0, index);
                    if (timing.IsKeyFrame == true)
                    {
                        Assert.Equal(new MediaTimestamp(keyFrames * 12, Clock), timing.PresentationTime);
                        keyFrames++;
                    }
                    reordered |= timing.PresentationTime != timing.DecodeTime;
                }
                Assert.Equal(4, keyFrames);
                Assert.True(reordered);
                source.Reads.Clear();
                using (MediaPacket restart = await reader.ReadPacketAtAsync(0, 12))
                {
                    Assert.True(restart.IsKeyFrame);
                }
                long secondGopStart = source.Reads.Min(read => read.Offset);
                source.Reads.Clear();
                using MemoryStream initialization = new();
                await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(reader, 0,
                    framing == "avc.annex-b" ? annexB : avc, format, target, allocator,
                    options: new() { EntropyCoding = H264EntropyCoding.Cabac, Quantizer = 18 });
                await session.WriteInitializationAsync(initialization);
                Assert.Empty(source.Reads);
                foreach (int number in new[] { 1, 0 })
                {
                    source.Reads.Clear();
                    await VerifySegmentAsync(session, number, initialization, engine, allocator, reference);
                    Assert.NotEmpty(source.Reads);
                    if (number == 1)
                    {
                        Assert.All(source.Reads, read => Assert.True(read.Offset >= secondGopStart));
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task VerifySegmentAsync(AvcHlsTranscodeSession session, int number, MemoryStream initialization,
            MediaEngine engine, MediaBufferAllocator allocator, byte[] reference)
        {
            using MemoryStream fragment = new();
            await fragment.WriteAsync(initialization.GetBuffer().AsMemory(0, (int)initialization.Length));
            HlsMediaSegment segment = await session.WriteSegmentAsync(number, fragment);
            int first = number * FramesPerWindow;
            Assert.Equal(new MediaTimestamp(first, Clock), segment.Start);
            Assert.Equal(new MediaDuration(FramesPerWindow, Clock), segment.Duration);
            fragment.Position = 0;
            await using RandomAccessStreamByteSource output = new(fragment, leaveOpen: true);
            await using VideoSession decoded = await engine.OpenVideoAsync(output, allocator, new(), streamIndex: null);
            for (int offset = 0; offset < FramesPerWindow; offset++)
            {
                int index = first + offset;
                using VideoFrame frame = Assert.IsType<VideoFrame>(await decoded.ReadFrameAsync());
                Assert.Equal(new MediaTimestamp(index, Clock), frame.Timestamp);
                Assert.Equal(new MediaDuration(1, Clock), frame.Duration);
                Assert.InRange(PictureError(frame, reference, index), 0, 4L * PictureBytes);
            }
            Assert.Null(await decoded.ReadFrameAsync());
        }

        private static long PictureError(VideoFrame frame, byte[] reference, int index)
        {
            Assert.Equal((Width, Height), (frame.Format.Width, frame.Format.Height));
            Assert.Equal(VideoPixelFormat.Yuv420P8, frame.Format.PixelFormat);
            int offset = index * PictureBytes;
            long error = 0;
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    foreach (byte sample in frame.GetRow(plane, row))
                    {
                        error += Math.Abs(sample - reference[offset++]);
                    }
                }
            }
            Assert.Equal((index + 1) * PictureBytes, offset);
            return error;
        }

        private static async ValueTask<byte[]> ReadReferenceAsync()
        {
            await using FileStream file = File.OpenRead(Path.Combine(Directory, "h264-display.yuv.gz"));
            await using GZipStream compressed = new(file, CompressionMode.Decompress);
            byte[] data = new byte[48 * PictureBytes];
            await compressed.ReadExactlyAsync(data);
            return data;
        }
    }
}
