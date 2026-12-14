// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs.G726;
using Mediana.Containers.Wave;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class G726Tests
    {
        [Theory]
        [InlineData(16000, "694d62dae1b41c40c27fce6ddcf0cf62e35e42e23f39d6cfda39418a33e74042",
            "f6c67f9244a1c66ba258074a40bcefc5e7e0ebb919de1803fe70c4489987d3bb", "4061a906cf7f7e6f810c91c481285a2d2858871569b5a39aad2e32de312a1d20")]
        [InlineData(24000, "b5dbcca62decea62e4f10c4294484209693eebddddde5006bd2edfa14e465963",
            "af113766a164b1b47b783b07ab0c0a0a0ba75305445cf842791500ca0384b18a", "0011fb3ea33d9f9be7dd369ed79f9063a96a9f6474834ea1e6a279d82d0a1391")]
        [InlineData(32000, "94c7d7b22b89c63f0dd2c522cdf50e882d3a5f72c574c1c2b7afbb1e4f9d79c4",
            "557adcd5bd8fcb0234112c4b21a5de4987a48151ba442c7c52489c4ce069f3af", "7df5440561e3304c9391657d2ea03690b30b16eb1767061bc5670cacd599f555")]
        [InlineData(40000, "65dd545c39c6d5365101d416ee519f12c92777d9025f49a7d39e0079cd7d90df",
            "04f14f68fddbcfd0224212af88a6c6041bbf1389ae76de9d6ba0e216bf821fd4", "ab1b06148a1215fe3080cfa7aee184e750606097b7f7c7654e8380321ba81ebf")]
        public void PackedAudioMatchesItuUniformPcmReference(int rate, string mostFirstHash, string leastFirstHash, string decodedHash)
        {
            short[] samples = CreateSignal();
            foreach (G726Packing packing in Enum.GetValues<G726Packing>())
            {
                G726Configuration configuration = new(rate, packing);
                G726PayloadEncoder encoder = new(configuration);
                G726PayloadDecoder decoder = new(configuration);
                byte[] encoded = new byte[configuration.GetPayloadSize(samples.Length)];
                short[] decoded = new short[samples.Length];
                int offset = 0;
                int byteOffset = 0;
                foreach (int count in new[] { 24, 160, 8, 832 })
                {
                    int bytes = configuration.GetPayloadSize(count);
                    Assert.Equal(bytes, encoder.Encode(samples.AsSpan(offset, count), encoded.AsSpan(byteOffset, bytes)));
                    Assert.Equal(count, decoder.Decode(encoded.AsSpan(byteOffset, bytes), decoded.AsSpan(offset, count)));
                    offset += count;
                    byteOffset += bytes;
                }

                string expected = packing == G726Packing.MostSignificantFirst ? mostFirstHash : leastFirstHash;
                Assert.Equal(expected, Hash(encoded));
                Assert.Equal(decodedHash, Hash(MemoryMarshal.AsBytes(decoded.AsSpan())));
                encoder.Reset();
                decoder.Reset();
                encoder.Encode(samples, encoded);
                decoder.Decode(encoded, decoded);
                Assert.Equal(expected, Hash(encoded));
                Assert.Equal(decodedHash, Hash(MemoryMarshal.AsBytes(decoded.AsSpan())));
            }
        }

        [Theory]
        [InlineData(16000)]
        [InlineData(24000)]
        [InlineData(32000)]
        [InlineData(40000)]
        public async Task WaveProbeAndDecodePreserveTimelineAcrossPackingGroups(int rate)
        {
            G726Configuration configuration = new(rate, G726Packing.MostSignificantFirst);
            short[] source = CreateSignal()[..1023];
            byte[] payload = new byte[configuration.GetPayloadSize(source.Length)];
            new G726PayloadEncoder(configuration).Encode(source, payload);
            short[] expected = new short[source.Length];
            new G726PayloadDecoder(configuration).Decode(payload, expected, source.Length);

            byte[] wave = CreateWave(configuration, payload, source.Length);
            G726DecoderFactory factory = new();
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new WaveReaderFactory(new WaveReadOptions { SamplesPerPacket = 27 }))
                .AddAudioDecoder(factory)
                .AddStreamMetadataReader(factory)
                .Build();

            await using RandomAccessStreamByteSource probe = new(new MemoryStream(wave));
            MediaInfo info = await engine.ProbeAsync(probe);
            EncodedStreamInfo stream = Assert.Single(info.Streams);
            TimeBase clock = G726Configuration.SampleClock;
            Assert.Equal(G726Configuration.CodecId, stream.CodecId);
            Assert.Equal(new MediaDuration(source.Length, clock), stream.CodedDuration);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
            Assert.Equal(8000, metadata.SampleRate);
            Assert.Equal(1, metadata.ChannelCount);

            await using RandomAccessStreamByteSource input = new(new MemoryStream(wave));
            await using AudioSession session = await engine.OpenAudioAsync(input, 0);
            int position = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(position, clock), frame.Timestamp);
                    Assert.True(MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span)
                        .SequenceEqual(expected.AsSpan(position, frame.SamplesPerChannel)));
                    position += frame.SamplesPerChannel;
                }
            }
            Assert.Equal(source.Length, position);
        }

        private static byte[] CreateWave(G726Configuration configuration, byte[] payload, int samples)
        {
            const int dataOffset = 58;
            byte[] wave = new byte[dataOffset + payload.Length + (payload.Length & 1)];
            "RIFF"u8.CopyTo(wave);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
            "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 18);
            BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(20), (ushort)WaveCompressedAudioEncoding.G726);
            BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(22), 1);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), G726Configuration.SampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), configuration.BitRate / 8);
            // WAVE's declared block size does not reset G.726 or split the packed codes.
            BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(32), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(34), (ushort)configuration.BitsPerSample);
            "fact"u8.CopyTo(wave.AsSpan(38));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(42), 4);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(46), samples);
            "data"u8.CopyTo(wave.AsSpan(50));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(54), payload.Length);
            payload.CopyTo(wave.AsSpan(dataOffset));
            return wave;
        }

        private static short[] CreateSignal()
        {
            short[] samples = new short[1024];
            for (int i = 0; i < samples.Length; i++)
            {
                if (i / 96 % 4 != 0)
                {
                    samples[i] = (short)(((i * 73 % 193 - 96) * 211) + ((i * i % 251) * (i / 300)));
                }
            }
            return samples;
        }

        private static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
    }
}
