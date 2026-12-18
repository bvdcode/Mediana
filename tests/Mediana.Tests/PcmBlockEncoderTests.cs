// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Alac;
using Mediana.Codecs.Flac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Tests
{
    public class PcmBlockEncoderTests
    {
        [Theory]
        [InlineData(true, 4096)]
        [InlineData(false, 4096)]
        [InlineData(true, 4095)]
        [InlineData(false, 4095)]
        public void InputReturnFailureReleasesUnpublishedPacketAndRequiresReset(bool alac, int samples)
        {
            AudioFormat format = new(48000, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "front-center");
            TimeBase clock = new(1, format.SampleRate);
            using FailingReturnMemoryPool pool = new(format.GetBufferSize(samples));
            MediaBufferAllocator allocator = new(1024 * 1024, pool);
            IAudioEncoderFactory factory = alac ? new AlacEncoderFactory() : new FlacEncoderFactory();
            using (IMediaEncoder<AudioFrame> encoder = factory.Create(format, clock, allocator))
            {
                using (AudioFrame frame = AudioSamplePreparationTestInput.CreateFrame(format, samples, allocator))
                {
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                }
                Assert.Throws<IOException>(() => encoder.Receive());
                Assert.Equal(0, allocator.AllocatedBytes);
                Assert.Throws<InvalidOperationException>(() => encoder.Receive());
                Assert.Throws<InvalidOperationException>(() => encoder.CompleteInput());
                encoder.Reset();
                using AudioFrame replay = AudioSamplePreparationTestInput.CreateFrame(format, samples, allocator);
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(replay));
                encoder.CompleteInput();
                using MediaPacket packet = encoder.Receive().Value;
                Assert.Equal(replay.Timestamp, packet.PresentationTime);
                Assert.Equal(replay.Duration, packet.Duration);
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
