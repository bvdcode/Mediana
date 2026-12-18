// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspRtcpTests
    {
        private const string Audio = "m=audio 0 RTP/AVP 96\r\na=rtpmap:96 PCMU/8000";
        private const string Sender = "80C800060000002A123456789ABCDEF0FFFFFFB00000000500000005";
        private const string Description = "81CA00030000002A0105636C6F636B00";

        [Fact]
        public async Task InterleavedMediaAndReceptionStatisticsIgnoreTheSameSequenceOutlier()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int[] indexes = [0, 12002, 1, 2];
            byte[][] packets = [.. indexes.Select(i => RtspTestPeer.Packet(i, (uint)i * 160, false, [(byte)i]))];
            Task server = RtspTestPeer.ServeAsync(listener, RtspTransport.InterleavedTcp, "audio", Audio,
                packets, timeout.Token, sendGoodbye: true);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator memory = new(512 * 1024);
            await using (RtspReader reader = await RtspReader.OpenAsync(address, memory, cancellationToken: timeout.Token))
            {
                for (int index = 0; index < 3; index++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(index, packet.Data.Span[0]);
                    Assert.Equal(160L * index, packet.PresentationTime?.Value);
                }
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
                RtspReceptionInfo info = Assert.IsType<RtspReceptionInfo>(reader.GetReceptionInfo(0));
                Assert.Equal(65536u, info.Reception.ExtendedHighestSequence);
                Assert.Equal(0, info.Reception.CumulativeLost);
            }
            await server;
            Assert.Equal(0, memory.AllocatedBytes);
        }

        [Theory]
        [InlineData(RtspTransport.InterleavedTcp)]
        [InlineData(RtspTransport.UnicastUdp)]
        public async Task SendsReceptionStatisticsOverTheNegotiatedControlTransport(RtspTransport transport)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            int[] indexes = [0, 1, 2, 4];
            byte[][] packets = [.. indexes.Select(i => RtspTestPeer.Packet(i, (uint)i * 160, false, [(byte)i]))];
            Task<byte[]?> server = RtspTestPeer.ServeAsync(listener, transport, "audio", Audio, packets, timeout.Token,
                sendGoodbye: true, initialControl: Convert.FromHexString(Sender + Description), expectReport: true);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator memory = new(512 * 1024);
            await using (RtspReader reader = await RtspReader.OpenAsync(address, memory, new() { Transport = transport }, timeout.Token))
            {
                Assert.Null(reader.GetReceptionInfo(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetReceptionInfo(1));
                foreach (int i in indexes)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(i, packet.Data.Span[0]);
                    Assert.Equal(160L * i, packet.PresentationTime?.Value);
                }
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
                RtspReceptionInfo info = Assert.IsType<RtspReceptionInfo>(reader.GetReceptionInfo(0));
                Assert.Equal("clock", info.CanonicalName);
                Assert.Equal(1, info.Reception.CumulativeLost);
                Assert.Equal(65538u, info.Reception.ExtendedHighestSequence);
                Assert.Equal(0xFFFFFFB0u, info.TimestampOrigin);
                Assert.Equal(8000, info.ClockRate);
                Assert.True(info.TryGetNtpTimestamp(new MediaTimestamp(500, new TimeBase(1, 1000)), out ulong clock));
                Assert.Equal(0x123456791ABCDEF0UL, clock);
            }

            byte[] reply = Assert.IsType<byte[]>(await server);
            Assert.Equal(60, reply.Length);
            Assert.Equal("81C90007", Convert.ToHexString(reply.AsSpan(0, 4)));
            uint reporter = BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(4));
            Assert.NotEqual(42u, reporter);
            Assert.Equal("0000002A3300000100010002", Convert.ToHexString(reply.AsSpan(8, 12)));
            Assert.Equal(0x56789ABCu, BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(24)));
            Assert.True(BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(28)) > 0);
            Assert.Equal("81CA0006", Convert.ToHexString(reply.AsSpan(32, 4)));
            Assert.Equal(reporter, BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(36)));
            Assert.Equal("0110", Convert.ToHexString(reply.AsSpan(40, 2)));
            Assert.Equal(12, Convert.FromBase64String(System.Text.Encoding.ASCII.GetString(reply, 42, 16)).Length);
            Assert.Equal("0000", Convert.ToHexString(reply.AsSpan(58)));
            Assert.Equal(0, memory.AllocatedBytes);
        }

        [Fact]
        public async Task IgnoresUnrelatedClocksAndCountsDuplicatesBeforeFiltering()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            byte[] first = RtspTestPeer.Packet(0, 77, false, [1]);
            byte[] second = RtspTestPeer.Packet(1, 237, false, [2]);
            byte[] other = RtspTestPeer.Packet(2, 397, false, [3]);
            other[11] = 43;
            byte[] control = Convert.FromHexString(Sender + Description);
            control[7] = 43;
            control[35] = 43;
            Task server = RtspTestPeer.ServeAsync(listener, RtspTransport.InterleavedTcp, "audio", Audio,
                [first, first, second, other], timeout.Token, sendGoodbye: true, announceTimestamp: false, initialControl: control);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator memory = new(65536);
            await using (RtspReader reader = await RtspReader.OpenAsync(address, memory,
                new() { SendReceiverReports = false }, timeout.Token))
            {
                using MediaPacket a = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(0, a.PresentationTime?.Value);
                using MediaPacket b = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(160, b.PresentationTime?.Value);
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
                RtspReceptionInfo info = Assert.IsType<RtspReceptionInfo>(reader.GetReceptionInfo(0));
                Assert.Equal(uint.MaxValue - 2, info.TimestampOrigin);
                Assert.Equal(-1, info.Reception.CumulativeLost);
                Assert.Null(info.CanonicalName);
                Assert.Null(info.Sender);
                Assert.False(info.TryGetNtpTimestamp(default, out _));
            }
            await server;
            Assert.Equal(0, memory.AllocatedBytes);
        }
    }
}
