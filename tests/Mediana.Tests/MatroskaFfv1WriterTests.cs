// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Ffv1;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MatroskaFfv1WriterTests
    {
        private static readonly TimeBase Clock = new(1, 1000);

        [Fact]
        public async Task IndexedMatroskaPreservesVariableDurationColorAndSamplesAcrossSeeks()
        {
            VideoColorInfo color = new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709,
                ColorRange.Full, ChromaLocation.Center);
            VideoFormat format = new(19, 13, VideoPixelFormat.Yuv420P8, color, new(4, 3));
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Ffv1EncoderFactory().Create(format, Clock, allocator, 4);
            using MemoryStream destination = new();
            long[] starts = [17, 61, 130];
            long[] durations = [25, 39, 43];
            await using (IContainerWriter writer = new MatroskaWriterFactory().Create(destination, [encoder.Stream], allocator))
            {
                for (int index = 0; index < starts.Length; index++)
                {
                    using VideoFrame input = Ffv1EncoderTests.CreateFrame(format, allocator, index);
                    using VideoFrame timed = input.WithTiming(new(starts[index], Clock), new(durations[index], Clock));
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(timed));
                    using MediaPacket packet = encoder.Receive().Value;
                    await writer.WritePacketAsync(packet);
                }
                await writer.CompleteAsync();
                Assert.Equal(destination.Length, destination.Position);
                Assert.Equal(0, allocator.AllocatedBytes);
            }

            await using RandomAccessStreamByteSource source = new(new MemoryStream(destination.ToArray(), writable: false));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory()).AddVideoDecoder(new Ffv1DecoderFactory()).Build();
            await using VideoSession session = await engine.OpenVideoAsync(source);
            Assert.True(session.CanSeek);
            Assert.Equal("ffv1", session.Stream.CodecId);
            for (int index = 0; index < starts.Length; index++)
            {
                await VerifyFrameAsync(session, format, allocator, index, starts[index], durations[index]);
            }
            Assert.Null(await session.ReadFrameAsync());
            foreach (int index in new[] { 2, 0, 1, 2 })
            {
                await session.SeekAsync(new(starts[index], Clock));
                await VerifyFrameAsync(session, format, allocator, index, starts[index], durations[index]);
            }
        }

        [Fact]
        public async Task DuplicateTimeIsRejectedWithoutChangingTheWrittenFile()
        {
            VideoFormat format = new(16, 16, VideoPixelFormat.Yuv444P8);
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Ffv1EncoderFactory().Create(format, Clock, allocator);
            using MemoryStream destination = new();
            await using IContainerWriter writer = new MatroskaWriterFactory().Create(destination, [encoder.Stream], allocator);
            using VideoFrame input = Ffv1EncoderTests.CreateFrame(format, allocator, 0);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            using MediaPacket packet = encoder.Receive().Value;
            await Assert.ThrowsAsync<OperationCanceledException>(() => writer.WritePacketAsync(packet, new(true)).AsTask());
            Assert.Equal(0, destination.Length);
            await writer.WritePacketAsync(packet);
            long length = destination.Length;
            await Assert.ThrowsAsync<InvalidDataException>(() => writer.WritePacketAsync(packet).AsTask());
            Assert.Equal(length, destination.Length);
            await writer.CompleteAsync();
        }

        private static async Task VerifyFrameAsync(VideoSession session, VideoFormat format, MediaBufferAllocator allocator,
            int index, long timestamp, long duration)
        {
            using VideoFrame expected = Ffv1EncoderTests.CreateFrame(format, allocator, index);
            using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal(new MediaTimestamp(timestamp, Clock), frame.Timestamp);
            Assert.Equal(new MediaDuration(duration * 1_000_000, new(1, 1_000_000_000)), frame.Duration);
            Assert.Equal(format.SampleAspectRatio, frame.Format.SampleAspectRatio);
            Assert.Equal(format.GetColorInterpretation(), frame.Format.GetColorInterpretation());
            Assert.True(expected.Data.Span.SequenceEqual(frame.Data.Span));
        }
    }
}
