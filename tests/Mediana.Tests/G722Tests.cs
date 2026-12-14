// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs;
using Mediana.Codecs.G722;
using Mediana.Containers.Wave;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class G722Tests
    {
        private static readonly TimeBase sampleClock = new(1, G722Configuration.WidebandSampleRate);

        [Theory]
        [InlineData(64000, "3fa43de1db0aedbe48d1da4f3f185311010de0f679af20e079788b7fe03fee36")]
        [InlineData(56000, "682c881967f62b803765ca95cddcadbb1783fcd96fe6493d26f11b6a017806c4")]
        [InlineData(48000, "202fa770b2c5dae0a7297af4bc0b7f76d051c2c1d93507838807cee061d70383")]
        public void AllRatesMatchFfmpeg(int bitRate, string expected)
        {
            short[] input = CreateSignal();
            byte[] reference = new byte[input.Length / 2];
            G722PayloadEncoder fullRate = new(G722Configuration.Wideband64);
            Assert.Equal(reference.Length, fullRate.Encode(input, reference));
            Assert.Equal("095e12490408660fb21f793f9cd2c89d7cf63ffdfc3b963a827766dcd062d066", Hash(reference));

            foreach (G722Packing packing in Enum.GetValues<G722Packing>())
            {
                G722Configuration configuration = new(bitRate, packing);
                G722PayloadDecoder decoder = new(configuration);
                G722PayloadEncoder encoder = new(configuration);
                short[] output = new short[input.Length];
                byte[] packet = new byte[configuration.GetPayloadSize(input.Length)];
                Assert.Equal(packet.Length, encoder.Encode(input, packet));
                Assert.Equal(input.Length, decoder.Decode(packet, output, input.Length));
                Assert.Equal(expected, Hash(MemoryMarshal.AsBytes(output.AsSpan())));
            }
        }

        [Theory]
        [InlineData(64000, G722Packing.OctetAligned, 16000)]
        [InlineData(56000, G722Packing.Packed, 16000)]
        [InlineData(48000, G722Packing.Packed, 8000)]
        public void AudioFactoriesKeepStateAndTimingAcrossShortFrames(int bitRate, G722Packing packing, int sampleRate)
        {
            short[] input = CreateSignal()[..109];
            TimeBase clock = new(1, sampleRate);
            AudioFormat format = new(sampleRate, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "mono");
            G722Configuration configuration = new(bitRate, packing, sampleRate);
            G722PayloadEncoder directEncoder = new(configuration);
            G722PayloadDecoder directDecoder = new(configuration);
            byte[] payload = new byte[configuration.GetPayloadSize(input.Length)];
            short[] expected = new short[input.Length];
            directEncoder.Encode(input, payload);
            directDecoder.Decode(payload, expected, input.Length);

            MediaBufferAllocator allocator = new(65536);
            short[] decoded = new short[input.Length];
            int outputPosition = 0;
            using IMediaEncoder<AudioFrame> encoder = new G722EncoderFactory(configuration)
                .Create(format, G722Configuration.RtpTimeBase, allocator, streamIndex: 4);
            Assert.Equal(clock, encoder.Stream.TimeBase);
            using IMediaCodec<MediaPacket, AudioFrame> decoder = new G722DecoderFactory().Create(encoder.Stream, allocator);
            int offset = 0;
            foreach (int length in new[] { 1, 1, 15, 2, 75, 14, 1 })
            {
                ReadOnlySpan<byte> inputBytes = MemoryMarshal.AsBytes(input.AsSpan(offset, length));
                using WritableMediaBuffer writable = allocator.Allocate(inputBytes.Length);
                inputBytes.CopyTo(writable.Span);
                using MediaBuffer buffer = writable.Publish();
                using AudioFrame frame = new(format, length, buffer, new MediaTimestamp(offset + 80, clock));
                Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                DrainPackets();
                offset += length;
            }
            encoder.CompleteInput();
            DrainPackets();
            Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
            Assert.Equal(input.Length, outputPosition);
            Assert.Equal(expected, decoded);
            Assert.Equal(0, allocator.AllocatedBytes);

            void DrainPackets()
            {
                CodecOutput<MediaPacket> result = encoder.Receive();
                while (result.Status == CodecOutputStatus.Available)
                {
                    using MediaPacket packet = result.Value;
                    Assert.Equal(4, packet.StreamIndex);
                    Assert.Equal(outputPosition == 0, packet.IsKeyFrame);
                    Assert.Equal(new MediaTimestamp(outputPosition + 80, clock), packet.PresentationTime);
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    using AudioFrame pcm = decoder.Receive().Value;
                    Assert.Equal(packet.Duration, pcm.Duration);
                    Assert.Equal(packet.PresentationTime, pcm.Timestamp);
                    MemoryMarshal.Cast<byte, short>(pcm.GetPlane(0).Span).CopyTo(decoded.AsSpan(outputPosition));
                    outputPosition += pcm.SamplesPerChannel;
                    result = encoder.Receive();
                }
            }
        }

        [Theory]
        [InlineData(800, 0x028f)]
        [InlineData(799, 0x028f)]
        [InlineData(800, 0x0065)]
        public async Task WaveProbeAndDecodeShareFactSampleCount(int samples, ushort tag)
        {
            byte[] wave = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "G722", "mono.wav"));
            int formatChunk = wave.AsSpan().IndexOf("fmt "u8);
            BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(formatChunk + 8), tag);
            int fact = wave.AsSpan().IndexOf("fact"u8);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(fact + 8), samples);
            G722DecoderFactory codec = new();
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new WaveReaderFactory(new WaveReadOptions { SamplesPerPacket = 33 }))
                .AddAudioDecoder(codec)
                .AddStreamMetadataReader(codec)
                .Build();

            await using RandomAccessStreamByteSource input = new(new MemoryStream(wave));
            MediaInfo info = await engine.ProbeAsync(input);
            EncodedStreamInfo stream = Assert.Single(info.Streams);
            Assert.Equal(G722Configuration.CodecId, stream.CodecId);
            Assert.Equal(new MediaDuration(samples, sampleClock), stream.CodedDuration);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
            Assert.Equal(16000, metadata.SampleRate);
            Assert.Equal(1, metadata.ChannelCount);

            await using RandomAccessStreamByteSource decodeInput = new(new MemoryStream(wave));
            await using AudioSession session = await engine.OpenAudioAsync(decodeInput, 0);
            using MemoryStream result = new();
            int position = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(position, sampleClock), frame.Timestamp);
                    await result.WriteAsync(frame.GetPlane(0));
                    position += frame.SamplesPerChannel;
                }
            }
            Assert.Equal(samples, position);
            if (samples == 800)
            {
                Assert.Equal("6fd655dad23db19da6372351038072282c97b7c1d4b05ceb23548ada555da761", Hash(result.ToArray()));
            }
        }

        private static short[] CreateSignal()
        {
            short[] input = new short[8192];
            uint state = 317;
            for (int i = 0; i < input.Length; i++)
            {
                state = unchecked(state * 1664525 + 1013904223);
                int triangular = ((i + 16) % 96 - 48) * 301;
                int noise = ((int)(state >> 20) - 2048) * (i / 1024);
                input[i] = (short)(triangular + noise);
            }
            return input;
        }

        private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
