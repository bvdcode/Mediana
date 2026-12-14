// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Mediana.Codecs.Pcm;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspL16Tests
    {
        [Theory]
        [InlineData(10, 44100, 2, "", RtspTransport.InterleavedTcp)]
        [InlineData(11, 44100, 1, "", RtspTransport.UnicastUdp)]
        [InlineData(96, 16000, 1, "\r\na=rtpmap:96 L16/16000", RtspTransport.InterleavedTcp)]
        [InlineData(112, 48000, 2, "\r\na=rtpmap:112 L16/48000/2", RtspTransport.UnicastUdp)]
        [InlineData(117, 96000, 4, "\r\na=rtpmap:117 L16/96000/4\r\na=fmtp:117 channel-order=DV.LRCWo", RtspTransport.UnicastUdp)]
        public async Task MediaEngineDecodesCompleteChannelGroupsAcrossWrap(byte type, int rate, int channels,
            string attributes, RtspTransport transport)
        {
            short[] source = Enumerable.Range(0, 493 * channels).Select(i => unchecked((short)(i * 641 - 32768))).ToArray();
            List<byte[]> packets = Packetize(source, type, channels);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            bool goodbye = transport == RtspTransport.InterleavedTcp;
            string description = FormattableString.Invariant($"m=audio 0 RTP/AVP {type}{attributes}");
            Task server = RtspTestPeer.ServeAsync(listener, transport, "audio", description, packets, timeout.Token, goodbye);
            MediaBufferAllocator allocator = new(512 * 1024);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/audio");
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator,
                new RtspReaderOptions { Transport = transport }, timeout.Token))
            {
                RtpL16Format storage = Assert.IsType<RtpL16Format>(Assert.Single(reader.Streams).Format);
                Assert.Equal((rate, channels), (storage.SampleRate, storage.ChannelCount));
                MediaEngine engine = new MediaEngineBuilder().AddAudioDecoder(new PcmDecoderFactory()).Build();
                await using AudioSession decoded = engine.OpenAudio(reader, allocator, cancellationToken: timeout.Token);
                int offset = 0;
                foreach (byte[] packet in packets)
                {
                    using AudioFrame frame = Assert.IsType<AudioFrame>(await decoded.ReadFrameAsync(timeout.Token));
                    Assert.Equal(new MediaTimestamp(offset, new TimeBase(1, rate)), frame.Timestamp);
                    Assert.Equal(storage.GetMetadata().ChannelOrder, frame.Format.Channels);
                    Assert.Equal((packet.Length - 12) / storage.BlockAlignment, frame.SamplesPerChannel);
                    Assert.True(MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span)
                        .SequenceEqual(source.AsSpan(offset * channels, frame.SamplesPerChannel * channels)));
                    offset += frame.SamplesPerChannel;
                }
                Assert.Equal(source.Length, offset * channels);
                if (goodbye)
                {
                    Assert.Null(await decoded.ReadFrameAsync(timeout.Token));
                }
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static List<byte[]> Packetize(short[] samples, byte type, int channels)
        {
            List<byte[]> packets = [];
            Span<byte> payload = stackalloc byte[333];
            RtpL16Packetizer sender = new(samples, channels);
            uint position = 0;
            while (sender.TryWritePayload(payload, out int written, out int ticks))
            {
                byte[] packet = RtspTestPeer.Packet(packets.Count, position, position == 0, payload[..written]);
                packet[1] = (byte)((packet[1] & 0x80) | type);
                packets.Add(packet);
                position += (uint)ticks;
            }
            return packets;
        }
    }
}
