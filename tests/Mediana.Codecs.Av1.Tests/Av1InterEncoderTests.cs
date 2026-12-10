// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1InterEncoderTests
    {
        [Theory]
        [InlineData(39, 35, true)]
        [InlineData(65, 41, false)]
        [InlineData(128, 80, false)]
        public void EncodesMovingPicturesWithPeriodicRandomAccess(int width, int height, bool monochrome)
        {
            VideoFormat format = new(width, height, monochrome ? VideoPixelFormat.Gray8 : VideoPixelFormat.Yuv420P8);
            TimeBase timeBase = new(1, 30);
            MediaBufferAllocator memory = new(32 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Av1EncoderFactory(88, 3).Create(format, timeBase, memory);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new Av1DecoderFactory().Create(encoder.Stream, memory);
            for (int index = 0; index < 8; index++)
            {
                using VideoFrame original = CreateMovingPicture(format, timeBase, memory, index);
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(original));
                Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(original));
                using MediaPacket packet = encoder.Receive().Value;
                bool independent = index % 3 == 0;
                Assert.Equal(independent, packet.IsKeyFrame);
                Assert.Equal(original.Timestamp, packet.PresentationTime);
                Assert.Equal(original.Timestamp, packet.DecodeTime);
                if (independent) { decoder.Reset(); }
                Av1ObuReader obus = new(packet.Data.Span);
                Assert.True(obus.TryRead(out int type, out _) && type == (independent ? 1 : 6));
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                using VideoFrame decoded = decoder.Receive().Value;
                Assert.Equal(original.Timestamp, decoded.Timestamp);
                Assert.Equal(format.Height, decoded.Format.Height);
                Assert.Equal(format.Width, decoded.Format.Width);
            }
            encoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            decoder.Reset();
            Assert.Equal(0, memory.AllocatedBytes);
        }

        [Fact]
        public void ResetDiscardingAnInterPictureRestartsTheReferenceChain()
        {
            VideoFormat format = new(73, 51, VideoPixelFormat.Yuv420P8);
            TimeBase clock = new(1, 25);
            MediaBufferAllocator memory = new(16 * 1024 * 1024);
            using IMediaEncoder<VideoFrame> encoder = new Av1EncoderFactory(100, 30).Create(format, clock, memory);
            using VideoFrame frame = CreateMovingPicture(format, clock, memory, 0);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            using MediaPacket first = encoder.Receive().Value;
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            encoder.Reset();
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            using MediaPacket restarted = encoder.Receive().Value;
            Assert.True(restarted.IsKeyFrame);
            Assert.True(first.Data.Span.SequenceEqual(restarted.Data.Span));
        }

        private static VideoFrame CreateMovingPicture(VideoFormat format, TimeBase clock, MediaBufferAllocator memory, int frame)
        {
            PlaneLayout[] planes = format.CreateTightLayout();
            PlaneLayout last = planes[^1];
            using WritableMediaBuffer buffer = memory.Allocate(last.Offset + last.Stride * last.Height);
            for (int plane = 0; plane < planes.Length; plane++)
            {
                PlaneLayout layout = planes[plane];
                for (int y = 0; y < layout.Height; y++)
                {
                    Span<byte> row = buffer.Span.Slice(layout.Offset + y * layout.Stride, layout.RowBytes);
                    for (int x = 0; x < row.Length; x++)
                    {
                        int shift = plane == 0 ? frame : (frame + 1) / 2;
                        int value = (x + shift) * 11 + y * 17 + (((x + shift) / 7) ^ (y / 5)) * 63;
                        row[x] = (byte)value;
                    }
                }
            }
            using MediaBuffer encoded = buffer.Publish();
            return new(format, encoded, planes, new(frame, clock), new(1, clock));
        }
    }
}
