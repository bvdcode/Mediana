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
    public class H264ParallelSliceEncodingTests
    {
        [Theory]
        [InlineData(14, false, false, 0)]
        [InlineData(34, false, true, 3)]
        [InlineData(48, true, false, 3)]
        [InlineData(66, true, true, 6)]
        public void ParallelSlicesPreservePictureBoundariesTimingAndOwnership(
            int height, bool deblocking, bool rateControl, int secondSliceStart)
        {
            const int width = 46;
            const int pictureCount = 5;
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            VideoFormat format = H264EncoderTests.Format(width, height);
            TimeBase clock = new(1, 1000);
            H264EncoderOptions options = new()
            {
                ParallelSliceEncoding = true,
                KeyFrameInterval = TimeSpan.FromMilliseconds(120),
                Deblocking = deblocking ? new() : null,
                RateControl = rateControl ? new() { BitRate = 240000 } : null
            };
            using (H264Encoder encoder = H264Encoder.Create(format, clock, allocator, options))
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(encoder.Stream, allocator))
            {
                H264DecoderOptions decoderOptions = new();
                H264Configuration configuration = H264Configuration.Parse(encoder.Stream.Configuration.Span, decoderOptions.HeaderLimits);
                byte[][] packets = new byte[pictureCount][];
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int index = 0; index < pictureCount; index++)
                    {
                        using VideoFrame input = H264EncoderTests.Frame(format, allocator, index);
                        Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                        using MediaPacket packet = Assert.IsType<MediaPacket>(encoder.Receive().Value);
                        if (pass == 0)
                        {
                            packets[index] = packet.Data.ToArray();
                        }
                        else
                        {
                            Assert.Equal(packets[index], packet.Data.ToArray());
                        }

                        H264AccessUnit unit = H264AccessUnitReader.Read(packet.Data, configuration, decoderOptions);
                        IReadOnlyList<H264SliceRegion> slices = H264SliceHeaders.Read(unit, decoderOptions, default);
                        int[] starts = secondSliceStart == 0 ? [0] : [0, secondSliceStart];
                        Assert.Equal(starts, slices.Select(slice => slice.Header.FirstMacroblock));
                        H264SliceKind kind = index % 3 == 0 ? H264SliceKind.I : H264SliceKind.P;
                        Assert.All(slices, slice => Assert.Equal(kind, slice.Header.Kind));
                        Assert.Equal(input.Timestamp, packet.PresentationTime);
                        Assert.Equal(packet.PresentationTime, packet.DecodeTime);
                        Assert.Equal(input.Duration, packet.Duration);
                        Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                        using VideoFrame decoded = Assert.IsType<VideoFrame>(decoder.Receive().Value);
                        Assert.Equal(width, decoded.Format.Width);
                        Assert.Equal(height, decoded.Format.Height);
                        Assert.Equal(input.Timestamp, decoded.Timestamp);
                    }

                    encoder.CompleteInput();
                    decoder.CompleteInput();
                    Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
                    Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
                    encoder.Reset();
                    decoder.Reset();
                }
            }

            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void CabacRejectsParallelSlicesBeforeAllocating()
        {
            MediaBufferAllocator allocator = new(65536);
            H264EncoderOptions options = new() { EntropyCoding = H264EntropyCoding.Cabac, ParallelSliceEncoding = true };
            Assert.Throws<NotSupportedException>(() =>
                H264Encoder.Create(H264EncoderTests.Format(32, 32), new(1, 1000), allocator, options));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void BothSlicesRespectTheSharedBufferLimit()
        {
            const int packetLimit = 512;
            VideoFormat format = H264EncoderTests.Format(96, 64);
            H264EncoderOptions options = new() { ParallelSliceEncoding = true, MaximumPacketBytes = packetLimit };
            MediaBufferAllocator measure = new(65536);
            byte[] configuration = H264EncoderConfiguration.Create(format, measure, options, out _);
            H264SequenceParameterSet sequence = H264Configuration.Parse(configuration).Sequences[0];
            long pictureBytes;
            using (H264Picture picture = new(sequence, measure, H264SliceKind.I))
            {
                pictureBytes = measure.AllocatedBytes;
            }

            MediaBufferAllocator limited = new(pictureBytes + packetLimit - 1);
            using VideoFrame input = H264EncoderTests.Frame(format, measure, 0);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), limited, options);
            MediaMemoryLimitException failure = Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(input));
            Assert.Equal(packetLimit, failure.RequestedBytes);
            Assert.Equal(0, limited.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => encoder.Receive());
            encoder.Reset();
            Assert.Throws<MediaMemoryLimitException>(() => encoder.TrySend(input));
            Assert.Equal(0, limited.AllocatedBytes);
        }
    }
}
