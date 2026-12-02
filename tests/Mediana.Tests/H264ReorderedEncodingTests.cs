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
    public class H264ReorderedEncodingTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReorderedPicturesKeepInputPresentationClocksAcrossGopsAndVariableDurations(bool temporal)
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            TimeBase timeBase = new(1, 1000);
            H264EncoderOptions options = new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                Deblocking = new(),
                TemporalQuantization = temporal,
                KeyFrameInterval = TimeSpan.FromMilliseconds(198),
                BidirectionalPrediction = new() { MaximumFrameDuration = new(50, timeBase) }
            };
            using H264Encoder encoder = H264Encoder.Create(format, timeBase, allocator, options);
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264DecoderFactory().Create(encoder.Stream, allocator);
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
