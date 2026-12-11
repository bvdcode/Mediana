// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana.Codecs.Alac.Tests
{
    public class AlacEncoderTests
    {
        [Theory]
        [InlineData(AudioSampleFormat.Signed16, 1, false)]
        [InlineData(AudioSampleFormat.Signed16, 2, true)]
        [InlineData(AudioSampleFormat.Signed32, 1, true)]
        [InlineData(AudioSampleFormat.Signed32, 2, false)]
        [InlineData(AudioSampleFormat.Signed32, 2, true)]
        public async Task ClassicMp4RoundTripPreservesPcmAndPartialPacketLength(AudioSampleFormat sampleFormat, int channels, bool noise)
        {
            const int sampleRate = 48000;
            const int samples = 5000;
            string[] layout = channels == 1 ? ["front-center"] : ["front-left", "front-right"];
            AudioFormat format = new(sampleRate, sampleFormat, AudioStorageLayout.Interleaved, layout);
            TimeBase timeBase = new(1, sampleRate);
            Random random = new(42);
            int[] expected = new int[samples * channels];
            for (int i = 0; i < expected.Length; i++)
            {
                int value = noise ? (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1)
                    : (i / channels) % 200 < 140 ? 0 : (i % 300) * 86761;
                expected[i] = sampleFormat == AudioSampleFormat.Signed16 ? value & -65536 : value;
            }

            MediaBufferAllocator allocator = new(1024 * 1024);
            using MemoryStream file = new();
            int offset = 0;
            using (IMediaEncoder<AudioFrame> encoder = new AlacEncoderFactory().Create(format, timeBase, allocator))
            await using (IContainerWriter writer = new Mp4WriterFactory().Create(file, [encoder.Stream], allocator))
            {
                MediaOperationProgress result = await MediaOperations.EncodeAudioAsync(ReadAsync, encoder, writer);
                Assert.Equal(3, result.Frames);
                Assert.Equal(2, result.Packets);
                Assert.Equal(new MediaDuration(samples, timeBase), result.ProcessedDuration);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            file.Position = 0;
            await using RandomAccessStreamByteSource source = new(file);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory()).AddAudioDecoder(new AlacDecoderFactory()).Build();
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                int decoded = 0;
                while (await session.ReadFrameAsync() is AudioFrame frame)
                {
                    using (frame)
                    {
                        Assert.Equal(new MediaTimestamp(decoded, timeBase), frame.Timestamp);
                        int length = frame.SamplesPerChannel * channels;
                        Assert.True(MemoryMarshal.Cast<byte, int>(frame.GetPlane(0).Span).SequenceEqual(expected.AsSpan(decoded * channels, length)));
                        decoded += frame.SamplesPerChannel;
                    }
                }
                Assert.Equal(samples, decoded);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            ValueTask<AudioFrame?> ReadAsync(CancellationToken _)
            {
                int count = offset switch { 0 => 27, 27 => 4211, 4238 => 762, _ => 0 };
                if (count == 0) { return ValueTask.FromResult<AudioFrame?>(null); }
                using WritableMediaBuffer storage = allocator.Allocate(format.GetBufferSize(count));
                ReadOnlySpan<int> values = expected.AsSpan(offset * channels, count * channels);
                if (sampleFormat == AudioSampleFormat.Signed16)
                {
                    Span<short> pcm = MemoryMarshal.Cast<byte, short>(storage.Span);
                    for (int i = 0; i < values.Length; i++) { pcm[i] = (short)(values[i] >> 16); }
                }
                else
                {
                    values.CopyTo(MemoryMarshal.Cast<byte, int>(storage.Span));
                }
                using MediaBuffer data = storage.Publish();
                AudioFrame result = new(format, count, data, new MediaTimestamp(offset, timeBase));
                offset += count;
                return ValueTask.FromResult<AudioFrame?>(result);
            }
        }
    }
}
