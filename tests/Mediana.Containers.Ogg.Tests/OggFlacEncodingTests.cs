// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.Flac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Containers.Ogg.Tests
{
    public class OggFlacEncodingTests
    {
        [Theory]
        [InlineData(AudioSampleFormat.Signed16, 16, 2, false)]
        [InlineData(AudioSampleFormat.Signed32, 24, 2, false)]
        [InlineData(AudioSampleFormat.Signed32, 32, 8, true)]
        public async Task WritesExactPcmAndFinalGranuleAcrossShortAndContinuedPackets(AudioSampleFormat storage,
            int precision, int channels, bool noise)
        {
            const int sampleRate = 48000;
            const int samples = 4730;
            TimeBase clock = new(1, sampleRate * 2);
            string[] layout = channels == 2 ? ["front-left", "front-right"]
                : ["front-left", "front-right", "front-center", "low-frequency", "back-left", "back-right", "side-left", "side-right"];
            AudioFormat format = new(sampleRate, storage, AudioStorageLayout.Interleaved, layout);
            int[] expected = new int[samples * channels];
            Random random = new(426);
            int paddingMask = -1 << (32 - precision);
            for (int index = 0; index < expected.Length; index++)
            {
                int sample = noise ? (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1)
                    : (int)(Math.Sin(index / channels * 0.091) * 800000000) + (index % channels) * 65536;
                expected[index] = sample & paddingMask;
            }

            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            using MemoryStream output = new();
            int offset = 0;
            using (IMediaEncoder<AudioFrame> encoder = new FlacEncoderFactory(precision).Create(format, clock, allocator))
            await using (IContainerWriter writer = new OggWriterFactory(42).Create(output, [encoder.Stream], allocator))
            {
                MediaOperationProgress result = await MediaOperations.EncodeAudioAsync(ReadAsync, encoder, writer);
                Assert.Equal(3, result.Frames);
                Assert.Equal(2, result.Packets);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            if (noise) { Assert.True(output.Length > 2 * 65025); }

            output.Position = 0;
            await using RandomAccessStreamByteSource source = new(output);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new OggReaderFactory()).AddAudioDecoder(new FlacDecoderFactory()).Build();
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                int position = 0;
                while (await session.ReadFrameAsync() is AudioFrame frame)
                {
                    using (frame)
                    {
                        Assert.Equal(new MediaTimestamp(2 * position, clock), frame.Timestamp);
                        Assert.True(MemoryMarshal.Cast<byte, int>(frame.GetPlane(0).Span)
                            .SequenceEqual(expected.AsSpan(position * channels, frame.SamplesPerChannel * channels)));
                        position += frame.SamplesPerChannel;
                    }
                }
                Assert.Equal(samples, position);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            ValueTask<AudioFrame?> ReadAsync(CancellationToken _)
            {
                int count = offset switch { 0 => 173, 173 => 4500, 4673 => 57, _ => 0 };
                if (count == 0) { return ValueTask.FromResult<AudioFrame?>(null); }
                using WritableMediaBuffer data = allocator.Allocate(format.GetBufferSize(count));
                ReadOnlySpan<int> values = expected.AsSpan(offset * channels, count * channels);
                if (storage == AudioSampleFormat.Signed16)
                {
                    Span<short> pcm = MemoryMarshal.Cast<byte, short>(data.Span);
                    for (int i = 0; i < values.Length; i++) { pcm[i] = (short)(values[i] >> 16); }
                }
                else
                {
                    values.CopyTo(MemoryMarshal.Cast<byte, int>(data.Span));
                }
                using MediaBuffer buffer = data.Publish();
                AudioFrame frame = new(format, count, buffer, new MediaTimestamp(2L * offset, clock));
                offset += count;
                return ValueTask.FromResult<AudioFrame?>(frame);
            }
        }
    }
}
