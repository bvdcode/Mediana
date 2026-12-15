// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Vp8;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class Vp8EncoderTests
    {
        private static readonly TimeBase Clock = new(1, 30);

        [Theory]
        [InlineData(1, 1, 0)]
        [InlineData(65, 35, 0)]
        [InlineData(96, 64, 32)]
        [InlineData(47, 49, 127)]
        public void EncodedPicturesTravelThroughRtpWithTimingAndRandomAccess(int width, int height, int quantizer)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            VideoFormat format = new(width, height, VideoPixelFormat.Yuv420P8);
            using (Vp8Encoder encoder = new Vp8EncoderFactory(quantizer, 4).Create(format, Clock, allocator, 3))
            using (RtpTrackReceiver receiver = new(96, new RtpVp8DepacketizerFactory().Create(new(96, MediaKind.Video, "VP8", 90000, 1), 3, allocator)!))
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new Vp8DecoderFactory().Create(receiver.Stream, allocator))
            {
                Assert.Equal(StreamFormats.Vp8, encoder.Stream.Format);
                Assert.Equal("vp8", encoder.Stream.CodecId);
                Assert.Equal(3, encoder.Stream.StreamIndex);
                byte[] payload = new byte[127];
                ushort sequence = 0;
                IRandomAccessInspector inspector = new Vp8DecoderFactory().CreateRandomAccessInspector(encoder.Stream);
                for (int index = 0; index < 9; index++)
                {
                    using VideoFrame input = Picture(format, index);
                    if (index == 2)
                    {
                        encoder.RequestKeyFrame();
                    }
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                    Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(input));
                    using MediaPacket packet = encoder.Receive().Value;
                    Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                    Assert.Equal(input.Timestamp, packet.PresentationTime);
                    Assert.Equal(input.Timestamp, packet.DecodeTime);
                    Assert.Equal(input.Duration, packet.Duration);
                    bool key = index is 0 or 2 or 6;
                    Assert.Equal(key, packet.IsKeyFrame);
                    Assert.Equal(key, inspector.IsRandomAccess(packet));
                    if (key)
                    {
                        decoder.Reset();
                    }

                    RtpVp8Packetizer sender = new(packet.Data.Span, (ushort)index);
                    while (sender.TryWritePayload(payload, out int length, out bool marker))
                    {
                        Assert.True(receiver.Push(new(96, marker, sequence++, (uint)index * 3000, 42, payload.AsMemory(0, length))));
                    }
                    using MediaPacket received = Assert.IsType<MediaPacket>(receiver.Read());
                    Assert.True(packet.Data.Span.SequenceEqual(received.Data.Span));
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(received));
                    using VideoFrame decoded = decoder.Receive().Value;
                    Assert.Equal(new MediaTimestamp(index * 3000, new(1, 90000)), decoded.Timestamp);
                    Assert.Equal(width, decoded.Format.Width);
                    Assert.Equal(height, decoded.Format.Height);
                    double error = MeanAbsoluteError(input, decoded);
                    Assert.InRange(error, 0, quantizer switch { 0 => 1, 32 => 7, _ => 30 });
                }
                encoder.CompleteInput();
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void CancelledAndRejectedInputsLeaveTheReferenceAndKeyFrameCadenceIntact()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            VideoFormat format = new(64, 48, VideoPixelFormat.Yuv420P8);
            using VideoFrame input = Picture(format, 0);
            using VideoFrame mismatch = Picture(new(65, 48, VideoPixelFormat.Yuv420P8), 1);
            IVideoEncoderFactory factory = new Vp8EncoderFactory(32, 3);
            using IMediaEncoder<VideoFrame> encoder = factory.Create(format, Clock, allocator);
            encoder.TrySend(input);
            using MediaPacket first = encoder.Receive().Value;
            Assert.Throws<OperationCanceledException>(() => encoder.TrySend(input, new(true)));
            Assert.Throws<ArgumentException>(() => encoder.TrySend(mismatch));
            encoder.TrySend(input);
            encoder.CompleteInput();
            using MediaPacket next = encoder.Receive().Value;
            Assert.False(next.IsKeyFrame);
            Assert.True(next.Data.Length < first.Data.Length);
            Assert.Throws<InvalidOperationException>(() => encoder.TrySend(input));
            encoder.Reset();
            encoder.TrySend(input);
            using MediaPacket restarted = encoder.Receive().Value;
            Assert.True(restarted.IsKeyFrame);
            Assert.True(first.Data.Span.SequenceEqual(restarted.Data.Span));
            encoder.TrySend(input);
            encoder.Reset();
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(first.Data.Length + next.Data.Length + restarted.Data.Length, allocator.AllocatedBytes);
        }

        [Fact]
        public void BudgetFailureDoesNotAdvanceThePredictionChain()
        {
            MediaBufferAllocator allocator = new(32768);
            VideoFormat format = new(64, 48, VideoPixelFormat.Yuv420P8);
            using VideoFrame input = Picture(format, 0);
            using Vp8Encoder encoder = new Vp8EncoderFactory(20, 2).Create(format, Clock, allocator);
            encoder.TrySend(input);
            encoder.Receive().Value.Dispose();
            using (WritableMediaBuffer pressure = allocator.Allocate(19000))
            {
                Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(input));
            }
            encoder.TrySend(input);
            using MediaPacket next = encoder.Receive().Value;
            Assert.False(next.IsKeyFrame);
            encoder.Reset();
            Assert.Equal(next.Data.Length, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(-1, 20)]
        [InlineData(128, 20)]
        [InlineData(32, 0)]
        public void InvalidConfigurationFailsBeforeAllocation(int quantizer, int interval)
        {
            MediaBufferAllocator allocator = new(1);
            Vp8EncoderFactory factory = new(quantizer, interval);
            Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create(new(16, 16, VideoPixelFormat.Yuv420P8), Clock, allocator));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static double MeanAbsoluteError(VideoFrame input, VideoFrame decoded)
        {
            long error = 0;
            int count = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                for (int y = 0; y < input.Planes[plane].Height; y++)
                {
                    ReadOnlySpan<byte> source = input.GetRow(plane, y);
                    ReadOnlySpan<byte> target = decoded.GetRow(plane, y);
                    for (int x = 0; x < source.Length; x++)
                    {
                        error += Math.Abs(source[x] - target[x]);
                        count++;
                    }
                }
            }
            return (double)error / count;
        }

        internal static VideoFrame Picture(VideoFormat format, int index)
        {
            int stride = format.Width + 13;
            int chroma = (format.Width + 1) / 2;
            int rows = (format.Height + 1) / 2;
            int u = 3 + stride * format.Height;
            int v = u + stride * rows;
            PlaneLayout[] planes = [new(3, stride, format.Width, format.Height), new(u, stride, chroma, rows), new(v, stride, chroma, rows)];
            MediaBufferAllocator allocator = new(1024 * 1024);
            using WritableMediaBuffer storage = allocator.Allocate(v + stride * rows);
            storage.Span.Fill(255);
            foreach (PlaneLayout plane in planes)
            {
                for (int y = 0; y < plane.Height; y++)
                {
                    for (int x = 0; x < plane.RowBytes; x++)
                    {
                        storage.Span[plane.Offset + y * stride + x] = (byte)(16 + ((x * 5 + y * 3 + index * 9) % 220));
                    }
                }
            }
            using MediaBuffer buffer = storage.Publish();
            return new(format, buffer, planes, new(index, Clock), new(1, Clock));
        }
    }
}
