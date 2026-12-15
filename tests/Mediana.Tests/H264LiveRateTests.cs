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
    public class H264LiveRateTests
    {
        [Fact]
        public void ChangesPreserveFractionalCreditAndUseNewRateForElapsedMediaTime()
        {
            TimeBase clock = new(1, 3);
            H264RateController controller = new(new() { BitRate = 96, BufferDuration = TimeSpan.FromSeconds(1) }, clock, 26);
            controller.Commit(new(0, clock), 26, 10, true);
            controller.SetBitRate(72);
            Assert.Equal(4, controller.Prepare(new(1, clock), 1, false).MaximumBytes);
            controller.Commit(new(1, clock), 26, 4, false);
            controller.SetBitRate(288);
            Assert.Equal(14, controller.Prepare(new(2, clock), 1, false).MaximumBytes);
            controller.Reset();
            Assert.Equal(96, controller.BitRate);
            Assert.Equal(12, controller.Prepare(new(-1, clock), 1, true).MaximumBytes);
        }

        [Theory]
        [InlineData(H264EntropyCoding.Cavlc)]
        [InlineData(H264EntropyCoding.Cabac)]
        public void ChangesKeepPendingOutputReferencesAndClock(H264EntropyCoding mode)
        {
            MediaBufferAllocator allocator = new(1 << 20);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            using (H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator,
                new() { EntropyCoding = mode, RateControl = new() { BitRate = 64000 } }))
            {
                IEncoderBitRateControl rate = encoder;
                EncodedStreamInfo stream = encoder.Stream;
                using VideoFrame first = H264EncoderTests.Frame(format, allocator, 0);
                using VideoFrame second = H264EncoderTests.Frame(format, allocator, 1);
                encoder.TrySend(first);
                Assert.Throws<ArgumentOutOfRangeException>(() => rate.SetTargetBitRate(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => rate.SetTargetBitRate(50000000));
                Assert.Equal(64000, rate.TargetBitRate);
                rate.SetTargetBitRate(32000);
                using MediaPacket key = encoder.Receive().Value!;
                Assert.True(key.IsKeyFrame);
                encoder.TrySend(second);
                using MediaPacket predicted = encoder.Receive().Value!;
                Assert.False(predicted.IsKeyFrame);
                Assert.Equal(second.Timestamp, predicted.PresentationTime);
                Assert.Equal(32000, rate.TargetBitRate);
                Assert.Same(stream, encoder.Stream);
                encoder.CompleteInput();
                Assert.Throws<InvalidOperationException>(() => rate.SetTargetBitRate(16000));
                encoder.Reset();
                Assert.Equal(64000, rate.TargetBitRate);
                encoder.TrySend(first);
                using MediaPacket replay = encoder.Receive().Value!;
                Assert.Equal(key.Data.ToArray(), replay.Data.ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ChangingFixedQuantizerModeIsRejectedWithoutFaultingTheEncoder()
        {
            MediaBufferAllocator allocator = new(1 << 20);
            VideoFormat format = H264EncoderTests.Format(32, 32);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator);
            Assert.Null(encoder.TargetBitRate);
            Assert.Throws<InvalidOperationException>(() => encoder.SetTargetBitRate(20000));
            using VideoFrame first = H264EncoderTests.Frame(format, allocator, 0);
            encoder.TrySend(first);
            using MediaPacket key = encoder.Receive().Value!;
            Assert.True(key.IsKeyFrame);
            encoder.Dispose();
            Assert.Throws<ObjectDisposedException>(() => encoder.SetTargetBitRate(20000));
        }
    }
}
