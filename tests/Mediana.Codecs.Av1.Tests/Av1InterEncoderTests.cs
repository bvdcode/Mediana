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
        [InlineData(2, 0, false)]
        [InlineData(-2, 0, false)]
        [InlineData(0, 2, false)]
        [InlineData(0, -2, false)]
        [InlineData(24, -16, true)]
        [InlineData(-18, 26, true)]
        public void FindsMotionAndReturnsTheExactPrediction(int column, int row, bool hasNear)
        {
            Av1SequenceHeader geometry = default(Av1SequenceHeader) with { Width = 64, Height = 64, Monochrome = true, BitDepth = 8 };
            byte[] reference = new byte[geometry.SampleCount];
            for (int y = 0; y < geometry.Height; y++)
            {
                for (int x = 0; x < geometry.Width; x++)
                {
                    reference[y * geometry.Stride + x] = (byte)(9 * x + 13 * y + ((x / 6) ^ (y / 7)) * 17);
                }
            }

            Span<byte> samples = stackalloc byte[64];
            Span<byte> prediction = stackalloc byte[64];
            const int xOffset = 24;
            const int yOffset = 24;
            Av1MotionBlock translated = new() { Column = column, Row = row };
            Av1MotionCompensation.PredictUnscaled(samples, geometry, reference, 0, xOffset, yOffset, 8, 8, translated);

            Av1EncoderMotionPredictors predictors = hasNear ? new(new(16, 8, 640), new(row, column, 620)) : default;
            Av1MotionBlock found = Av1EncoderMotionSearch.Select(samples, reference, geometry, xOffset, yOffset, predictors,
                quantizerStep: 8, intraCost: 4096, prediction);

            Assert.Equal(hasNear ? Av1EncoderMotionSearch.NearMode : Av1EncoderMotionSearch.NewMode, found.Mode);
            Assert.Equal(column, found.Column);
            Assert.Equal(row, found.Row);
            Assert.True(samples.SequenceEqual(prediction));
        }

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
