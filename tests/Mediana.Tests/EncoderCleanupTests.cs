// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mp3;
using Mediana.Codecs.Pcm;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class EncoderCleanupTests
    {
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public void AudioCancellationAndFailedInputReturnReleaseWorkspaceAndAllowReset(bool aac, bool receive)
        {
            const int samples = 1024;
            AudioFormat format = AacEncoderTests.Format(48000, 1);
            using FailingReturnMemoryPool pool = new(format.GetBufferSize(samples));
            MediaBufferAllocator allocator = new(1024 * 1024, pool);
            IAudioEncoderFactory factory = aac ? new AacEncoderFactory() : new Mp3EncoderFactory();
            using (IMediaEncoder<AudioFrame> encoder = factory.Create(format, new(1, format.SampleRate), allocator))
            {
                using (AudioFrame prefix = AacEncoderTests.Frame(format, allocator, 0, 16))
                {
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(prefix));
                    Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                }
                using (AudioFrame frame = AacEncoderTests.Frame(format, allocator, 16, samples))
                {
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                }
                using AudioFrame next = AacEncoderTests.Frame(format, allocator, 16 + samples, 1);
                VerifyCancellation(encoder, next, receive);
                Assert.Equal(format.GetBufferSize(1), allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void FailedFinalAacWorkspaceReturnDoesNotOrphanTheLastPacket()
        {
            MediaBufferAllocator probe = new(1024 * 1024);
            using AacEncoderWorkspace workspace = new(probe, 1);
            using FailingReturnMemoryPool pool = new(checked((int)probe.AllocatedBytes));
            MediaBufferAllocator allocator = new(1024 * 1024, pool);
            AudioFormat format = AacEncoderTests.Format(48000, 1);
            using AacEncoder encoder = AacEncoder.Create(format, new(1, format.SampleRate), allocator);
            using (AudioFrame frame = AacEncoderTests.Frame(format, allocator, 0, 1024))
            {
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            }
            encoder.CompleteInput();
            using MediaPacket first = encoder.Receive().Value;
            Assert.Throws<IOException>(() => encoder.Receive());
            Assert.Equal(first.Data.Length, allocator.AllocatedBytes);
            encoder.Reset();
            first.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void FailedPcmInputReturnReleasesTheEncodedPacketAndAllowsReset()
        {
            const int samples = 3;
            TimeBase clock = new(1, 8000);
            AudioFormat format = new(8000, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "mono");
            using FailingReturnMemoryPool pool = new(format.GetBufferSize(samples));
            MediaBufferAllocator allocator = new(65536, pool);
            using IMediaEncoder<AudioFrame> encoder = new G711EncoderFactory(G711.MuLaw, samples).Create(format, clock, allocator);

            Send();
            Assert.Throws<IOException>(() => encoder.Receive());
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => encoder.Receive());

            encoder.Reset();
            Send();
            using (MediaPacket packet = encoder.Receive().Value)
            {
                Assert.Equal(new MediaTimestamp(7, clock), packet.PresentationTime);
                Assert.Equal(new MediaDuration(samples, clock), packet.Duration);
            }
            encoder.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);

            void Send()
            {
                using WritableMediaBuffer storage = allocator.Allocate(format.GetBufferSize(samples));
                using MediaBuffer data = storage.Publish();
                using AudioFrame frame = new(format, samples, data, new(7, clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            }
        }

        [Fact]
        public void FailedReferencePixelReturnStillReleasesPendingPacketAndPictureMetadata()
        {
            VideoFormat format = H264EncoderTests.Format(32, 32);
            int frameBytes = format.CreateTightLayout().Sum(plane => plane.Stride * plane.Height);
            using FailingReturnMemoryPool pool = new(frameBytes);
            MediaBufferAllocator allocator = new(1024 * 1024, pool);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator);
            using VideoFrame frame = H264EncoderTests.Frame(format, new(frameBytes), 0);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            VerifyCancellation(encoder, frame, receive: true);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void VideoCancellationAndFailedTemporalFrameReturnReleaseAllFramesAndAllowReset(bool receive)
        {
            VideoFormat format = H264EncoderTests.Format(30, 22);
            int frameBytes = format.CreateTightLayout().Sum(plane => plane.Stride * plane.Height);
            using FailingReturnMemoryPool pool = new(frameBytes);
            MediaBufferAllocator allocator = new(1024 * 1024, pool);
            using (H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator,
                new() { EntropyCoding = H264EntropyCoding.Cabac, TemporalQuantization = true }))
            {
                for (int index = 0; index < 3; index++)
                {
                    using VideoFrame frame = H264EncoderTests.Frame(format, allocator, index);
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                }
                using VideoFrame next = H264EncoderTests.Frame(format, allocator, 3);
                VerifyCancellation(encoder, next, receive);
                Assert.Equal(frameBytes, allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void VerifyCancellation<T>(IMediaEncoder<T> encoder, T next, bool receive) where T : class, IDisposable
        {
            CancellationToken token = new(true);
            AggregateException failure = receive
                ? Assert.Throws<AggregateException>(() => encoder.Receive(token))
                : Assert.Throws<AggregateException>(() => encoder.TrySend(next, token));
            Assert.Collection(failure.InnerExceptions,
                error => Assert.Equal(token, Assert.IsType<OperationCanceledException>(error).CancellationToken),
                error => Assert.IsType<IOException>(error));
            Assert.Throws<InvalidOperationException>(() => encoder.Receive());
            encoder.Reset();
            Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
        }
    }
}
