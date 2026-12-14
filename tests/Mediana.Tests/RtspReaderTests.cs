// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Mediana.Codecs.G726;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspReaderTests
    {
        [Fact]
        public async Task SequenceOnlyOriginReordersTheFirstDatagramsAndStartsTheClockOnDelivery()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            byte[][] datagrams = [RtspTestPeer.Packet(1, 210, false, [22]), RtspTestPeer.Packet(0, 50, false, [11])];
            Task server = RtspTestPeer.ServeAsync(listener, RtspTransport.UnicastUdp, "audio",
                "m=audio 0 RTP/AVP 96\r\na=rtpmap:96 PCMU/8000", datagrams, timeout.Token, announceTimestamp: false);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/example");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Transport = RtspTransport.UnicastUdp, UdpReorderDelay = TimeSpan.FromSeconds(2) };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(11, first.Data.Span[0]);
                Assert.Equal(0, first.PresentationTime?.Value);
                using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(22, second.Data.Span[0]);
                Assert.Equal(160, second.PresentationTime?.Value);
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(RtspTransport.InterleavedTcp, G726Packing.LeastSignificantFirst, 16000)]
        [InlineData(RtspTransport.InterleavedTcp, G726Packing.MostSignificantFirst, 24000)]
        [InlineData(RtspTransport.InterleavedTcp, G726Packing.LeastSignificantFirst, 32000)]
        [InlineData(RtspTransport.InterleavedTcp, G726Packing.MostSignificantFirst, 40000)]
        [InlineData(RtspTransport.UnicastUdp, G726Packing.MostSignificantFirst, 16000)]
        [InlineData(RtspTransport.UnicastUdp, G726Packing.LeastSignificantFirst, 24000)]
        [InlineData(RtspTransport.UnicastUdp, G726Packing.MostSignificantFirst, 32000)]
        [InlineData(RtspTransport.UnicastUdp, G726Packing.LeastSignificantFirst, 40000)]
        public async Task PlaysG726AcrossTimestampAndSequenceWrap(RtspTransport transport, G726Packing packing, int rate)
        {
            G726Configuration configuration = new(rate, packing);
            short[] signal = Enumerable.Range(0, 480).Select(i => (short)((i % 40 - 20) * 503)).ToArray();
            byte[] coded = new byte[configuration.GetPayloadSize(signal.Length)];
            new G726PayloadEncoder(configuration).Encode(signal, coded);
            short[] reference = new short[signal.Length];
            new G726PayloadDecoder(configuration).Decode(coded, reference);

            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = RtspTestPeer.ServeAsync(listener, transport, configuration, coded, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/example");
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator,
                new RtspReaderOptions { Transport = transport }, timeout.Token))
            {
                Assert.Equal(G726Configuration.CodecId, Assert.Single(reader.Streams).CodecId);
                MediaEngine engine = new MediaEngineBuilder().AddAudioDecoder(new G726DecoderFactory()).Build();
                await using AudioSession decoded = engine.OpenAudio(reader, allocator, cancellationToken: timeout.Token);
                for (int position = 0; position < signal.Length; position += 160)
                {
                    using AudioFrame frame = Assert.IsType<AudioFrame>(await decoded.ReadFrameAsync(timeout.Token));
                    Assert.Equal(new MediaTimestamp(position, G726Configuration.SampleClock), frame.Timestamp);
                    Assert.Equal(160, frame.SamplesPerChannel);
                    Assert.True(MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span)
                        .SequenceEqual(reference.AsSpan(position, 160)));
                }
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
