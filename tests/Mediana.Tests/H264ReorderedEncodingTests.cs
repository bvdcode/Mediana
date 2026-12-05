// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class H264ReorderedEncodingTests
    {
        [Fact]
        public void CoarseClockEncodesInPresentationOrderWhenNoFrameFitsReordering()
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            TimeBase clock = new(1, 5);
            using H264Encoder encoder = H264Encoder.Create(format, clock, allocator, new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                BidirectionalPrediction = new()
            });
            Assert.Equal(new MediaDuration(0, clock), encoder.DecodeTimeLead);
            for (int i = 0; i < 4; i++)
            {
                MediaTimestamp timestamp = new(i, clock);
                using VideoFrame pixels = H264EncoderTests.Frame(format, allocator, i);
                using VideoFrame frame = pixels.WithTiming(timestamp, new(1, clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                using MediaPacket packet = encoder.Receive().Value;
                Assert.Equal(timestamp, packet.PresentationTime);
                Assert.Equal(timestamp, packet.DecodeTime);
            }
            encoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
        }

        [Fact]
        public void BidirectionalWorkspaceRetainsSyntaxWithoutAllocatingPixels()
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator, new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                BidirectionalPrediction = new(),
            });
            H264SequenceParameterSet sequence = H264Configuration.Parse(encoder.Stream.Configuration.Span).Sequences[0];
            long startingBytes = allocator.AllocatedBytes;
            using H264Picture syntax = H264Picture.CreateForBidirectionalEncoding(sequence, allocator);
            long syntaxBytes = allocator.AllocatedBytes - startingBytes;
            using H264Picture decoded = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.B);
            long decodedBytes = allocator.AllocatedBytes - startingBytes - syntaxBytes;
            Assert.Equal(sequence.CodedWidth * sequence.CodedHeight * 3 / 2, decodedBytes - syntaxBytes);
            Assert.Throws<InvalidOperationException>(() => syntax.PublishPixels());
            using MediaBuffer published = decoded.PublishPixels();
            Assert.Throws<InvalidOperationException>(decoded.ResetForBidirectionalEncoding);

            syntax.SetMotion(H264ReferenceList.L0, 0, 0, 16, 16, 0, 2, -2);
            Assert.True(syntax.MotionAt(H264ReferenceList.L0, 0, 0).Available);
            syntax.ResetForBidirectionalEncoding();
            Assert.False(syntax.MotionAt(H264ReferenceList.L0, 0, 0).Available);
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        [InlineData(false, true, false)]
        public void ReorderedPicturesPreserveClocksAndDeblockingSettings(bool temporal, bool adaptive, bool deblocking)
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            TimeBase timeBase = new(1, 1000);
            H264EncoderOptions options = new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                Deblocking = deblocking ? new() { AlphaOffset = 1, BetaOffset = -2 } : null,
                TemporalQuantization = temporal,
                KeyFrameInterval = TimeSpan.FromMilliseconds(198),
                BidirectionalPrediction = new() { MaximumFrameDuration = new(50, timeBase), AdaptiveLumaTransform = adaptive }
            };
            using H264Encoder encoder = H264Encoder.Create(format, timeBase, allocator, options);
            H264Configuration configuration = H264Configuration.Parse(encoder.Stream.Configuration.Span);
            Assert.Equal(adaptive ? 100 : 77, configuration.Sequences[0].Profile);
            Assert.False(configuration.Pictures[0].Transform8x8);
            Assert.False(configuration.Pictures[(int)H264EncoderConfiguration.WeightedPictureId].Transform8x8);
            int transformId = (int)H264EncoderConfiguration.BidirectionalTransformPictureId;
            Assert.Equal(adaptive, configuration.Pictures.ContainsKey(transformId));
            if (adaptive)
            {
                Assert.True(configuration.Pictures[transformId].Transform8x8);
            }
            H264DecoderOptions decoderOptions = new();
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory(decoderOptions).Create(encoder.Stream, allocator);
            Assert.Equal(new MediaDuration(50, timeBase), encoder.DecodeTimeLead);
            int minimum = temporal ? H264TemporalQuantization.Capacity + 1 : 2;
            Assert.Equal(minimum, ((IIndependentVideoEncoder)encoder).MinimumBufferedFrames);
            long[] times = [0, 40, 80, 120, 160, 240, 280, 320, 360, 400, 440, 480];
            List<long> packetTimes = [];
            List<long> decodeTimes = [];
            List<long> decodedTimes = [];

            for (int index = 0; index < times.Length; index++)
            {
                long duration = index == 4 ? 80 : 40;
                using VideoFrame pixels = H264EncoderTests.Frame(format, allocator, index);
                using VideoFrame frame = pixels.WithTiming(new(times[index], timeBase), new(duration, timeBase));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                DrainEncoder(CodecOutputStatus.InputRequired);
            }
            encoder.CompleteInput();
            DrainEncoder(CodecOutputStatus.EndOfStream);
            decoder.CompleteInput();
            DrainDecoder(CodecOutputStatus.EndOfStream);
            Assert.Equal(new long[] { 0, 80, 40, 120, 160, 240, 320, 280, 400, 360, 440, 480 }, packetTimes);
            Assert.Equal(times.Select(time => time - 50), decodeTimes);
            Assert.Equal(times, decodedTimes);
            decoder.Dispose();
            encoder.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);

            void DrainEncoder(CodecOutputStatus expected)
            {
                while (true)
                {
                    CodecOutput<MediaPacket> output = encoder.Receive();
                    if (output.Status != CodecOutputStatus.Available)
                    {
                        Assert.Equal(expected, output.Status);
                        return;
                    }
                    using MediaPacket packet = output.Value;
                    H264AccessUnit unit = H264AccessUnitReader.Read(packet.Data, configuration, decoderOptions);
                    H264SliceHeader header = Assert.Single(H264SliceHeaders.Read(unit, decoderOptions, default)).Header;
                    Assert.Equal(deblocking ? 0 : 1, header.DeblockingIdc);
                    Assert.Equal(deblocking ? 2 : 0, header.AlphaOffset);
                    Assert.Equal(deblocking ? -4 : 0, header.BetaOffset);
                    packetTimes.Add(packet.PresentationTime!.Value.Value);
                    decodeTimes.Add(packet.DecodeTime!.Value.Value);
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    DrainDecoder(CodecOutputStatus.InputRequired);
                }
            }

            void DrainDecoder(CodecOutputStatus expected)
            {
                while (true)
                {
                    CodecOutput<VideoFrame> output = decoder.Receive();
                    if (output.Status != CodecOutputStatus.Available)
                    {
                        Assert.Equal(expected, output.Status);
                        return;
                    }
                    using VideoFrame frame = output.Value;
                    decodedTimes.Add(frame.Timestamp!.Value.Value);
                }
            }
        }
    }
}
