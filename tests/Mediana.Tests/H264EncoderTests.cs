// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264EncoderTests
    {
        [Theory]
        [InlineData(VideoScanMode.TopFieldFirst)]
        [InlineData(VideoScanMode.BottomFieldFirst)]
        [InlineData(VideoScanMode.TopField)]
        [InlineData(VideoScanMode.BottomField)]
        public void ProgressiveEncodingDoesNotRelabelFieldSamples(VideoScanMode mode)
        {
            MediaBufferAllocator allocator = new(4096);
            VideoFormat progressive = Format(4, 8);
            VideoFormat fields = new(4, 8, progressive.PixelFormat, progressive.Color, progressive.SampleAspectRatio, null, mode);
            Assert.Throws<NotSupportedException>(() => H264Encoder.Create(fields, new(1, 1000), allocator, new(), 0));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("avc-multislice-cabac", 26, 18)]
        [InlineData("avc-multislice-cavlc", 38, 18)]
        [InlineData("avc-weighted", 18, 12)]
        public async Task EveryEncodedPictureMatchesTheIndependentDecoder(string name, int qp, int count) =>
            await H264EncodingTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4"), name, qp, count);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BaselinePredictivePictureUsesIntra16ForASceneChange(bool deblocking)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            VideoFormat format = Format(32, 32);
            TimeBase clock = new(1, 1000);
            using H264Encoder encoder = H264Encoder.Create(format, clock, allocator,
                new() { Quantizer = 20, Deblocking = deblocking ? new() : null });
            using VideoFrame first = Frame(format, allocator, 0);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(first));
            using MediaPacket initial = encoder.Receive().Value!;

            PlaneLayout[] layout = format.CreateTightLayout();
            using WritableMediaBuffer storage = allocator.Allocate((int)layout[^1].EndOffset);
            storage.Span[..layout[1].Offset].Fill(222);
            storage.Span[layout[1].Offset..].Fill(128);
            using MediaBuffer data = storage.Publish();
            using VideoFrame changed = new(format, data, layout, new(40, clock), new(40, clock));
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(changed));
            using MediaPacket predicted = encoder.Receive().Value!;

            H264DecoderOptions options = new();
            H264Configuration configuration = H264Configuration.Parse(encoder.Stream.Configuration.Span, options.HeaderLimits);
            H264AccessUnit unit = H264AccessUnitReader.Read(predicted.Data, configuration, options);
            ReadOnlySpan<byte> nal = Assert.Single(unit.Slices).Span;
            H264BitReader bits = H264Nal.Payload(nal, H264Nal.Type(nal));
            H264SliceHeader header = H264SliceHeaderReader.Read(ref bits, unit.Configuration, nal[0]);
            Assert.Equal(H264SliceKind.P, header.Kind);
            Assert.Equal(0, bits.ReadUe());
            Assert.InRange(bits.ReadUe(), 6, 29);

            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(encoder.Stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(initial));
            using VideoFrame firstDecoded = decoder.Receive().Value!;
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(predicted));
            using VideoFrame decoded = decoder.Receive().Value!;
            Assert.Equal(changed.Timestamp, decoded.Timestamp);
            Assert.InRange(decoded.GetRow(0, 0)[0], 218, 226);
        }

        [Theory]
        [InlineData(32, 32, 0)]
        [InlineData(32, 32, 26)]
        [InlineData(30, 22, 38)]
        [InlineData(2, 2, 51)]
        public void EncodedPicturesAreIndependentlyRestartableAndPreserveFormat(int width, int height, int qp)
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            VideoFormat format = Format(width, height);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator, new() { Quantizer = qp }, streamIndex: 3);
            using VideoFrame input = Frame(format, allocator, 0);
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            Assert.Equal(CodecInputStatus.OutputRequired, encoder.TrySend(input));
            using MediaPacket packet = encoder.Receive().Value!;
            Assert.True(new H264RandomAccessInspector(encoder.Stream).IsIdr(packet));
            Assert.Equal(3, packet.StreamIndex);
            Assert.Equal(input.Timestamp, packet.PresentationTime);
            Assert.Equal(packet.PresentationTime, packet.DecodeTime);
            Assert.Equal(input.Duration, packet.Duration);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(encoder.Stream, allocator);
            decoder.TrySend(packet);
            decoder.CompleteInput();
            using VideoFrame decoded = decoder.Receive().Value!;
            Assert.Equal(format.Width, decoded.Format.Width);
            Assert.Equal(format.Height, decoded.Format.Height);
            Assert.Equal(format.Color, decoded.Format.Color);
            Assert.Equal(format.SampleAspectRatio, decoded.Format.SampleAspectRatio);
            if (qp <= 26)
            {
                double squared = 0;
                for (int index = 0; index < decoded.Data.Length; index++)
                {
                    double error = input.Data.Span[index] - decoded.Data.Span[index];
                    squared += error * error;
                }
                Assert.True(squared / decoded.Data.Length < 35);
            }
            encoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            encoder.Reset();
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
            using MediaPacket reset = encoder.Receive().Value!;
            Assert.Equal(packet.Data.ToArray(), reset.Data.ToArray());
            encoder.Dispose();
            decoder.Dispose();
            input.Dispose();
            decoded.Dispose();
            packet.Dispose();
            reset.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void TemporalQuantizationRetainsFramesUntilOutputAndDrainsAfterCompletion()
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            VideoFormat format = Format(30, 22);
            TimeBase clock = new(1, 1000);
            using H264Encoder encoder = H264Encoder.Create(format, clock, allocator, new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                Deblocking = new(),
                KeyFrameInterval = TimeSpan.FromMilliseconds(200),
                TemporalQuantization = true
            });
            for (int index = 0; index < 4; index++)
            {
                using VideoFrame input = Frame(format, allocator, index);
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
            }
            Assert.True(allocator.AllocatedBytes > 0);
            using CancellationTokenSource canceled = new();
            canceled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => encoder.Receive(canceled.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
            encoder.Reset();

            const int pictures = 13;
            for (int index = 0; index < pictures; index++)
            {
                using VideoFrame input = Frame(format, allocator, index);
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                if (index < 6)
                {
                    Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                }
                else
                {
                    using MediaPacket packet = encoder.Receive().Value;
                    Assert.Equal(new MediaTimestamp((index - 6) * 40, clock), packet.PresentationTime);
                }
            }
            encoder.CompleteInput();
            for (int index = pictures - 6; index < pictures; index++)
            {
                using MediaPacket packet = encoder.Receive().Value;
                Assert.Equal(new MediaTimestamp(index * 40, clock), packet.PresentationTime);
                Assert.Equal(new MediaDuration(40, clock), packet.Duration);
            }
            Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        internal static VideoFormat Format(int width, int height) => new(width, height, VideoPixelFormat.Yuv420P8,
            new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Limited, ChromaLocation.Left),
            new SampleAspectRatio(4, 3));

        internal static VideoFrame Frame(VideoFormat format, MediaBufferAllocator allocator, long index)
        {
            PlaneLayout[] layout = format.CreateTightLayout();
            using WritableMediaBuffer storage = allocator.Allocate(layout.Sum(plane => plane.Stride * plane.Height));
            for (int plane = 0; plane < 3; plane++)
            {
                for (int y = 0; y < layout[plane].Height; y++)
                {
                    for (int x = 0; x < layout[plane].RowBytes; x++)
                    {
                        storage.Memory.Span[layout[plane].Offset + y * layout[plane].Stride + x] =
                            (byte)(32 + (x * 2 + y * 3 + plane * 35 + index * 7) % 180);
                    }
                }
            }
            using MediaBuffer buffer = storage.Publish();
            return new(format, buffer, layout, new(index * 40, new(1, 1000)), new(40, new(1, 1000)));
        }
    }
}
