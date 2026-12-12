// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.Flac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class FlacEncoderPredictionTests
    {
        private static readonly TimeBase Clock = new(1, 48000);
        private static readonly AudioFormat Mono = new(48000, AudioSampleFormat.Signed32, AudioStorageLayout.Interleaved,
            ["front-center"]);

        [Theory]
        [InlineData(16)]
        [InlineData(24)]
        [InlineData(32)]
        public void LinearPredictionUsesSmallerSubframeAndPreservesEverySample(int precision)
        {
            int[] samples = new int[4096];
            for (int i = 0; i < samples.Length; i++)
            {
                double value = Math.ScaleB(Math.Sin(i * 0.31) + 0.4 * Math.Sin(i * 0.83), precision - 3);
                samples[i] = (int)Math.Round(value) << (32 - precision);
            }
            (int fixedSize, _) = EncodeAndVerify(samples, precision, linearPrediction: false);
            (int linearSize, int type) = EncodeAndVerify(samples, precision, linearPrediction: true);
            Assert.InRange(type, 32, 63);
            Assert.True(linearSize < fixedSize);
        }

        [Fact]
        public void FullScaleStepUsesVerbatimWhenFixedResidualExceedsFlacRange()
        {
            int[] samples = new int[4096];
            samples.AsSpan(0, 2048).Fill(int.MinValue);
            samples.AsSpan(2048).Fill(int.MaxValue);
            (_, int type) = EncodeAndVerify(samples, 32, linearPrediction: false);
            Assert.Equal(1, type);
        }

        private static (int Size, int SubframeType) EncodeAndVerify(int[] samples, int precision, bool linearPrediction)
        {
            MediaBufferAllocator allocator = new(2 * 1024 * 1024);
            (int Size, int SubframeType) result;
            using (IMediaEncoder<AudioFrame> encoder = new FlacEncoderFactory(precision) { EnableLinearPrediction = linearPrediction }
                .Create(Mono, Clock, allocator))
            using (WritableMediaBuffer writable = allocator.Allocate(Mono.GetBufferSize(samples.Length)))
            {
                samples.AsSpan().CopyTo(MemoryMarshal.Cast<byte, int>(writable.Span));
                using MediaBuffer storage = writable.Publish();
                using AudioFrame input = new(Mono, samples.Length, storage, new MediaTimestamp(0, Clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                encoder.CompleteInput();
                using MediaPacket encoded = encoder.Receive().Value;
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
                FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(encoder.Stream.Configuration.Span);
                Assert.True(FlacFrameHeader.TryRead(encoded.Data.Span, configuration, out FlacFrameHeader header));
                result = (encoded.Data.Length, encoded.Data.Span[header.ByteLength] >> 1);

                using IMediaCodec<MediaPacket, AudioFrame> decoder = new FlacDecoderFactory().Create(encoder.Stream, allocator);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(encoded));
                decoder.CompleteInput();
                using AudioFrame decoded = decoder.Receive().Value;
                Assert.True(samples.AsSpan().SequenceEqual(MemoryMarshal.Cast<byte, int>(decoded.GetPlane(0).Span)));
                Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            return result;
        }
    }
}
