// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.G729;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Tests
{
    public class G729EncodingTests
    {
        [Theory]
        [InlineData(AudioSampleFormat.Signed16)]
        [InlineData(AudioSampleFormat.Float32)]
        public void EncoderBuffersSplitFramesAndReportsPrimingAndPadding(AudioSampleFormat sampleFormat)
        {
            int[] pieces = [7, 31, 1, 159, 2, 87];
            short[] input = CreateSignal(pieces.Sum());
            int frameSize = G729Speech.SamplesPerFrame;
            int aligned = (input.Length + G729PayloadEncoder.PrimingSamples + frameSize - 1) / frameSize * frameSize;
            short[] padded = new short[aligned];
            input.CopyTo(padded, 0);
            byte[] expected = new byte[aligned / frameSize * G729Speech.BytesPerFrame];
            Assert.Equal(expected.Length, new G729PayloadEncoder().Encode(padded, expected));

            AudioFormat format = new(G729Speech.SampleRate, sampleFormat, AudioStorageLayout.Interleaved, "mono");
            MediaBufferAllocator allocator = new(65536);
            TimeBase clock = TimeBase.Common(G729Speech.SampleClock, new TimeBase(1, 44100));
            int sampleTicks = clock.Denominator / G729Speech.SampleRate;
            using IMediaEncoder<AudioFrame> encoder = new G729EncoderFactory().Create(format, clock, allocator, streamIndex: 4);
            IAudioEncoderTiming timing = Assert.IsAssignableFrom<IAudioEncoderTiming>(encoder);
            Assert.Equal(G729PayloadEncoder.PrimingSamples, timing.PrimingSamples);
            Assert.Null(timing.PaddingSamples);

            int consumed = 0;
            int written = 0;
            List<byte> packets = [];
            foreach (int count in pieces)
            {
                using WritableMediaBuffer storage = allocator.Allocate(format.GetBufferSize(count));
                if (sampleFormat == AudioSampleFormat.Signed16)
                {
                    input.AsSpan(consumed, count).CopyTo(MemoryMarshal.Cast<byte, short>(storage.Span));
                }
                else
                {
                    Span<float> floats = MemoryMarshal.Cast<byte, float>(storage.Span);
                    for (int i = 0; i < count; i++)
                    {
                        floats[i] = input[consumed + i] / 32768f;
                    }
                }
                using MediaBuffer data = storage.Publish();
                using AudioFrame frame = new(format, count, data, new MediaTimestamp(consumed * sampleTicks + 17, clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                Assert.Equal(CodecOutputStatus.InputRequired, ReceivePackets());
                consumed += count;
            }
            encoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, ReceivePackets());
            Assert.Equal(aligned - input.Length - timing.PrimingSamples, timing.PaddingSamples);
            Assert.Equal(aligned, written);
            Assert.Equal(expected, packets);
            Assert.Equal(0, allocator.AllocatedBytes);

            CodecOutputStatus ReceivePackets()
            {
                CodecOutput<MediaPacket> result;
                while ((result = encoder.Receive()).Status == CodecOutputStatus.Available)
                {
                    using MediaPacket packet = result.Value;
                    int samples = frameSize * G729Speech.GetFrameCount(packet.Data.Length);
                    Assert.Equal(4, packet.StreamIndex);
                    Assert.Equal(new MediaTimestamp(17 + written * sampleTicks, clock), packet.PresentationTime);
                    Assert.Equal(new MediaDuration(samples * sampleTicks, clock), packet.Duration);
                    packets.AddRange(packet.Data.ToArray());
                    written += samples;
                }
                return result.Status;
            }
        }

        private static short[] CreateSignal(int count)
        {
            short[] signal = new short[count];
            uint noise = 2713;
            for (int i = 0; i < signal.Length; i++)
            {
                noise = unchecked(1664525u * noise + 1013904223u);
                int triangle = Math.Min(i % 43, 42 - i % 43) - 10;
                signal[i] = (short)(triangle * 440 + ((int)(noise >> 24) - 128));
            }
            return signal;
        }
    }
}
