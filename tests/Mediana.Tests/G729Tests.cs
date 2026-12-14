// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs.G729;
using Mediana.Containers;
using Mediana.Containers.G729;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class G729Tests
    {
        private const int FixtureFrames = 73;
        private const string PcmHash = "88430807d1691819ea2fadf2de232aa12c30926b8809dd2e1702e7bef00f7333";
        private static string ReferencePath => Path.Combine(AppContext.BaseDirectory, "Data", "G729", "synthetic-erasure.bit");

        [Fact]
        public void PacketDecoderMatchesItuWithErasureAndParityError()
        {
            byte[] serial = File.ReadAllBytes(ReferencePath);
            byte[] frame = new byte[G729Speech.BytesPerFrame];
            short[] samples = new short[FixtureFrames * G729Speech.SamplesPerFrame];
            G729PayloadDecoder decoder = new();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < FixtureFrames; i++)
                {
                    Assert.True(G729Serial.TryReadFrame(serial.AsSpan(i * G729Serial.BytesPerFrame), frame, out bool erased));
                    Assert.Equal(i is 12 or 13, erased);
                    Span<short> pcm = samples.AsSpan(i * G729Speech.SamplesPerFrame, G729Speech.SamplesPerFrame);
                    int count = erased ? decoder.Conceal(1, pcm) : decoder.Decode(frame, pcm);
                    Assert.Equal(pcm.Length, count);
                }
                Assert.Equal(PcmHash, Hash(MemoryMarshal.AsBytes(samples.AsSpan())));
                decoder.Reset();
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task EngineDecodesG729BitWithExactPacketTimes(bool lengthKnown)
        {
            byte[] input = await File.ReadAllBytesAsync(ReferencePath);
            G729DecoderFactory codec = new();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new G729BitReaderFactory())
                .AddAudioDecoder(codec).AddStreamMetadataReader(codec).Build();
            int expectedSamples = FixtureFrames * G729Speech.SamplesPerFrame;
            await using (IByteSource source = Open(input, lengthKnown))
            {
                MediaInfo info = await engine.ProbeAsync(source);
                Assert.Equal("g729-bit", Assert.IsType<ContainerInfo>(info.Container).FormatId);
                EncodedStreamInfo stream = Assert.Single(info.Streams);
                Assert.Equal(G729Speech.CodecId, stream.CodecId);
                Assert.Equal(lengthKnown ? new MediaDuration(expectedSamples, G729Speech.SampleClock) : null, stream.CodedDuration);
                AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
                Assert.Equal(8000, metadata.SampleRate);
                Assert.Equal(1, metadata.ChannelCount);
            }

            await using IByteSource decodeSource = Open(input, lengthKnown);
            await using AudioSession session = await engine.OpenAudioAsync(decodeSource, 0);
            using MemoryStream output = new();
            int position = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(position, G729Speech.SampleClock), frame.Timestamp);
                    await output.WriteAsync(frame.GetPlane(0));
                    position += frame.SamplesPerChannel;
                }
            }

            Assert.Equal(expectedSamples, position);
            Assert.Equal(PcmHash, Hash(output.ToArray()));
        }

        [Fact]
        public void PacketDecoderRejectsTruncationWithoutConsumingState()
        {
            G729PayloadDecoder decoder = new();
            byte[] serial = File.ReadAllBytes(ReferencePath);
            byte[] frame = new byte[G729Speech.BytesPerFrame];
            Assert.True(G729Serial.TryReadFrame(serial, frame, out _));
            short[] output = new short[G729Speech.SamplesPerFrame];
            Assert.Throws<InvalidDataException>(() => decoder.Decode(frame.AsSpan(0, frame.Length - 1), output));
            Assert.Throws<ArgumentException>(() => decoder.Decode(frame, output.AsSpan(0, output.Length - 1)));
            decoder.Decode(frame, output);
            short[] baseline = new short[output.Length];
            new G729PayloadDecoder().Decode(frame, baseline);
            Assert.Equal(baseline, output);
        }

        private static IByteSource Open(byte[] input, bool lengthKnown) =>
            lengthKnown ? new RandomAccessStreamByteSource(new MemoryStream(input)) : new ShortReadSource(input);

        private static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
    }
}
