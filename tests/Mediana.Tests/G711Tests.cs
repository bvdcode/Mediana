// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs;
using Mediana.Codecs.Pcm;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class G711Tests
    {
        [Fact]
        public void AllInputValuesMatchItuSoftwareToolsLibrary()
        {
            CheckLaw(G711.ALaw, "38488f6fd710f4686360edc4d38639f96c491595ef93f8eb8d62d5e07ca6ce7b",
                "e04788d110e58ff8c70c93b8480190d973e3b67876b6119abbaec766cc75c174");
            CheckLaw(G711.MuLaw, "90c29de505fb68e766118303bd552a16005dcf810873698bee1d8f3b247ce28c",
                "3dab54339e520bb2c924826e3b72a917a2b612e9fd12fc867500f1d983a75827");
        }

        private static void CheckLaw(G711 law, string codeHash, string sampleHash)
        {
            short[] samples = Enumerable.Range(short.MinValue, 65536).Select(i => (short)i).ToArray();
            byte[] output = new byte[samples.Length + 1];
            output[^1] = 103;
            law.Encode(samples, output);
            Assert.Equal(103, output[^1]);
            Assert.Equal(codeHash, Convert.ToHexStringLower(SHA256.HashData(output.AsSpan(0, samples.Length))));
            for (int i = 0; i < samples.Length; i++)
            {
                Assert.Equal(output[i], law.Encode(samples[i]));
            }

            byte[] codes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            short[] decoded = new short[codes.Length];
            float[] normalized = new float[codes.Length];
            byte[] pcm = new byte[codes.Length * sizeof(short)];
            law.Decode(codes, decoded);
            law.DecodeFloat(codes, normalized);
            for (int i = 0; i < codes.Length; i++)
            {
                Assert.Equal(decoded[i], law.Decode(codes[i]));
                Assert.Equal(decoded[i] / 32768f, normalized[i]);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), decoded[i]);
            }
            Assert.Equal(sampleHash, Convert.ToHexStringLower(SHA256.HashData(pcm)));
        }

        [Fact]
        public void InvalidBuffersAndCancelledCallsDoNotModifyOutput()
        {
            byte[] data = [1, 2, 3, 4];
            Assert.Throws<ArgumentException>(() => G711.MuLaw.Encode(MemoryMarshal.Cast<byte, short>(data), data));
            Assert.Throws<ArgumentException>(() => G711.ALaw.Decode(data.AsSpan(0, 2), MemoryMarshal.Cast<byte, short>(data)));
            Assert.Throws<ArgumentOutOfRangeException>(() => G711.ALaw.DecodeFloat(data, new float[3]));
            Assert.Throws<OperationCanceledException>(() => G711.MuLaw.Encode([1, 2], data, new CancellationToken(true)));
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, data);
        }

        [Fact]
        public void PacketizationPreservesStereoClockAndShortTail()
        {
            TimeBase clock = new(1, 16000);
            AudioFormat format = new(16000, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "front-left", "front-right");
            short[] samples = [-30000, 700, 1, -17, 42, 900, -1, short.MaxValue, short.MinValue, 0];
            MediaBufferAllocator allocator = new(65536);
            foreach (G711 law in new[] { G711.ALaw, G711.MuLaw })
            {
                using IMediaEncoder<AudioFrame> encoder = new G711EncoderFactory(law, 3).Create(format, clock, allocator, 7);
                using IMediaCodec<MediaPacket, AudioFrame> decoder = new WaveCompressedAudioCodec(law.Encoding).Create(encoder.Stream, allocator);
                Send(0, 2);
                Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                Send(2, 3);
                Receive(0, 3);
                Assert.Equal(CodecOutputStatus.InputRequired, encoder.Receive().Status);
                encoder.CompleteInput();
                Receive(3, 2);
                Assert.Equal(CodecOutputStatus.EndOfStream, encoder.Receive().Status);
                encoder.Reset();
                Send(0, 3);
                Receive(0, 3);

                void Send(int start, int count)
                {
                    using WritableMediaBuffer data = allocator.Allocate(format.GetBufferSize(count));
                    MemoryMarshal.AsBytes(samples.AsSpan(2 * start, 2 * count)).CopyTo(data.Span);
                    using MediaBuffer buffer = data.Publish();
                    using AudioFrame frame = new(format, count, buffer, new MediaTimestamp(13 + start, clock));
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
                }

                void Receive(int start, int count)
                {
                    using MediaPacket packet = encoder.Receive().Value;
                    Assert.Equal(7, packet.StreamIndex);
                    Assert.True(packet.IsKeyFrame);
                    Assert.Equal(new MediaTimestamp(13 + start, clock), packet.PresentationTime);
                    Assert.Equal(new MediaDuration(count, clock), packet.Duration);
                    Assert.Equal(2 * count, packet.Data.Length);
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                    using AudioFrame frame = decoder.Receive().Value;
                    Assert.Equal(packet.PresentationTime, frame.Timestamp);
                    Assert.Equal(count, frame.SamplesPerChannel);
                    ReadOnlySpan<short> pcm = MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span);
                    for (int i = 0; i < count * 2; i++)
                    {
                        Assert.Equal(law.Decode(law.Encode(samples[start * 2 + i])), pcm[i]);
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("PCMA", 8)]
        [InlineData("PCMU", 0)]
        public void NegotiatedRtpDurationCountsChannelGroups(string encoding, byte staticType)
        {
            RtpAudioDepacketizerFactory factory = new();
            MediaBufferAllocator allocator = new(65536);
            RtpPayloadDescription mapping = new(98, MediaKind.Audio, encoding, 16000, 2);
            Assert.Null(factory.Create(mapping with { PayloadType = staticType }, 3, allocator));
            using IRtpDepacketizer reader = Assert.IsAssignableFrom<IRtpDepacketizer>(factory.Create(mapping, 3, allocator));
            TimeBase clock = new(1, 16000);
            MediaTimestamp timestamp = new(80, clock);
            RtpPacket datagram = new(98, false, 0, 80, 1, new byte[5]);
            Assert.Throws<InvalidDataException>(() => reader.Push(datagram, timestamp, 0));
            reader.Push(datagram with { Payload = new byte[6] }, timestamp, 0);
            using MediaPacket? packet = reader.Read();
            Assert.NotNull(packet);
            Assert.Equal(new MediaDuration(3, clock), packet.Duration);
            Assert.Equal(timestamp, packet.PresentationTime);
            Assert.Equal(2, WaveCompressedAudioConfiguration.ReadWaveFormat(reader.Stream.Configuration.Span)?.DecodedFormat.Channels.Count);
        }
    }
}
