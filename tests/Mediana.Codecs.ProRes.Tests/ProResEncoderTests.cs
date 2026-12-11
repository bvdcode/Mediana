// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.ProRes.Tests
{
    public class ProResEncoderTests
    {
        private static readonly TimeBase Clock = new(1, 30);

        [Fact]
        public async Task ProgressivePicturesRoundTripThroughIndexedQuickTimeWithExactClocks()
        {
            VideoFormat format = CreateFormat();
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new ProResEncoderFactory(1).Create(format, Clock, allocator);
            using MemoryStream movie = new();
            await using (IContainerWriter writer = new MovWriterFactory().Create(movie, [encoder.Stream], allocator))
            {
                for (int index = 0; index < 3; index++)
                {
                    using VideoFrame frame = CreateFrame(format, allocator, index);
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                    Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(frame));
                    using MediaPacket packet = encoder.Receive().Value;
                    Assert.True(packet.IsKeyFrame);
                    Assert.Equal(frame.Timestamp, packet.PresentationTime);
                    Assert.Equal(frame.Timestamp, packet.DecodeTime);
                    Assert.Equal(frame.Duration, packet.Duration);
                    await writer.WritePacketAsync(packet);
                }
                encoder.CompleteInput();
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
                await writer.CompleteAsync();
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            movie.Position = 0;
            await using RandomAccessStreamByteSource source = new(movie);
            await using (Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator))
            {
                Assert.Equal("qt  ", reader.MajorBrand);
                Assert.Equal("apcn", Assert.Single(reader.Tracks).SampleEntry);
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory()).AddVideoDecoder(new ProResDecoderFactory()).Build();
            await using RandomAccessStreamByteSource video = new(new MemoryStream(movie.ToArray(), writable: false));
            await using VideoSession session = await engine.OpenVideoAsync(video);
            foreach (int index in new[] { 2, 0, 1 })
            {
                MediaTimestamp timestamp = new(index, Clock);
                await session.SeekAsync(timestamp);
                using VideoFrame output = await session.ReadFrameAsync() ?? throw new InvalidDataException("Missing ProRes picture.");
                using VideoFrame input = CreateFrame(format, allocator, index);
                Assert.Equal(timestamp, output.Timestamp);
                Assert.Equal(new MediaDuration(1, Clock), output.Duration);
                Assert.Equal(format.GetColorInterpretation(), output.Format.GetColorInterpretation());
                Assert.Equal(format.SampleAspectRatio, output.Format.SampleAspectRatio);
                AssertApproximateSamples(input, output);
            }
        }

        [Fact]
        public void InvalidSamplesAndBudgetFailuresLeaveTheEncoderReadyForRetry()
        {
            VideoFormat format = CreateFormat();
            MediaBufferAllocator source = new(64 * 1024);
            MediaBufferAllocator workspace = new(128 * 1024);
            using VideoFrame good = CreateFrame(format, source, 1);
            using VideoFrame invalid = CreateFrame(format, source, 1, invalidSample: true);
            using IMediaEncoder<VideoFrame> encoder = new ProResEncoderFactory(4).Create(format, Clock, workspace);
            Assert.Throws<OperationCanceledException>(() => encoder.TrySend(good, new(true)));
            Assert.Throws<InvalidDataException>(() => encoder.TrySend(invalid));
            Assert.Equal(0, workspace.AllocatedBytes);
            using (WritableMediaBuffer busy = workspace.Allocate(100 * 1024))
            {
                Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(good));
                Assert.Equal(100 * 1024, workspace.AllocatedBytes);
            }
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(good));
            using (MediaPacket packet = encoder.Receive().Value)
            {
                Assert.Equal(packet.Data.Length, ProResFrameHeader.Read(packet.Data).FrameBytes);
            }
            Assert.Equal(0, workspace.AllocatedBytes);
        }

        private static VideoFormat CreateFormat() => new(129, 19, VideoPixelFormat.Yuv422P10,
            new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left), new(4, 3));

        private static VideoFrame CreateFrame(VideoFormat format, MediaBufferAllocator allocator, int index, bool invalidSample = false)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            using WritableMediaBuffer owner = allocator.Allocate(checked((int)planes[^1].EndOffset));
            for (int component = 0; component < planes.Length; component++)
            {
                PlaneLayout plane = planes[component];
                for (int row = 0; row < plane.Height; row++)
                {
                    Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(owner.Span.Slice(plane.Offset + row * plane.Stride, plane.RowBytes));
                    for (int column = 0; column < samples.Length; column++)
                    {
                        samples[column] = (ushort)(64 + (column * 9 + row * 13 + component * 73 + index * 23) % 860);
                    }
                }
            }
            if (invalidSample) { MemoryMarshal.Cast<byte, ushort>(owner.Span)[0] = 1024; }
            using MediaBuffer pixels = owner.Publish();
            return new(format, pixels, planes, new(index, Clock), new(1, Clock));
        }

        private static void AssertApproximateSamples(VideoFrame expected, VideoFrame actual)
        {
            Assert.Equal(expected.Format.Width, actual.Format.Width);
            Assert.Equal(expected.Format.Height, actual.Format.Height);
            for (int component = 0; component < expected.Planes.Count; component++)
            {
                for (int row = 0; row < expected.Planes[component].Height; row++)
                {
                    ReadOnlySpan<ushort> original = MemoryMarshal.Cast<byte, ushort>(expected.GetRow(component, row));
                    ReadOnlySpan<ushort> decoded = MemoryMarshal.Cast<byte, ushort>(actual.GetRow(component, row));
                    for (int x = 0; x < original.Length; x++)
                    {
                        Assert.InRange(Math.Abs(original[x] - decoded[x]), 0, 4);
                    }
                }
            }
        }
    }
}
