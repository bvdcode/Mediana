// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspTransportFeedbackTests
    {
        private const string Track = "m=audio 0 RTP/AVPF 96\r\na=rtpmap:96 PCMU/8000\r\n";

        [Theory]
        [InlineData(false, true, false)]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        public async Task ReportsTransportGapsIndependentlyOfRtpSequenceAndPlayout(bool onRequest, bool timed, bool sessionLevel)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            string extension = onRequest ? RtpTransportSequence.RequestExtensionUri : RtpTransportSequence.ExtensionUri;
            string mapping = $"a=extmap:18/sendonly {extension}\r\n";
            string description = (sessionLevel ? mapping + Track : Track + mapping) + "a=rtcp-fb:* transport-cc";
            byte[][] packets = Packets(onRequest, timed);
            Task<byte[]?> server = RtspTestPeer.ServeAsync(listener, RtspTransport.UnicastUdp, "audio", description,
                packets, timeout.Token, sendGoodbye: true, expectReport: true);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new()
            {
                Transport = RtspTransport.UnicastUdp,
                UdpReorderDelay = TimeSpan.FromMilliseconds(500),
                TransportFeedback = new(256, TimeSpan.FromMilliseconds(150))
            };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token))
            {
                for (int i = 0; i < 4; i++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(i, packet.Data.Span[0]);
                    Assert.Equal(160L * i, packet.PresentationTime?.Value);
                }
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(0, reader.GetReceptionInfo(0)?.Reception.CumulativeLost);
            }
            byte[] reply = Assert.IsType<byte[]>(await server);
            Verify(reply, timed);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("96", "sendonly", true, false)]
        [InlineData("96", "sendonly", false, true)]
        [InlineData("96", "recvonly", true, true)]
        [InlineData("97", "sendonly", true, true)]
        public async Task SendsNoFeedbackWithoutPermissionOrNegotiation(string target, string direction, bool enabled, bool reports)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            string description = Track + $"a=extmap:18/{direction} {RtpTransportSequence.RequestExtensionUri}\r\na=rtcp-fb:{target} transport-cc";
            Task<byte[]?> server = RtspTestPeer.ServeAsync(listener, RtspTransport.UnicastUdp, "audio", description,
                Packets(true, true), timeout.Token);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new()
            {
                Transport = RtspTransport.UnicastUdp,
                SendReceiverReports = reports,
                TransportFeedback = enabled ? new(256, TimeSpan.FromMilliseconds(150)) : null
            };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token))
            {
                for (int i = 0; i < 4; i++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(i, packet.Data.Span[0]);
                }
            }
            Assert.Null(await server);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[][] Packets(bool onRequest, bool timed)
        {
            RtpTransportSequenceWriter transport = new(18, 65534);
            RtpPacketWriter writer = new(96, 42, 65534) { Transport = transport };
            RtpPacketWriter other = new(97, 43, 5) { Transport = transport };
            byte[][] packets = new byte[4][];
            for (int i = 0; i < packets.Length; i++)
            {
                if (i == 1)
                {
                    other.WritePacket([0], 0, false, new byte[32]);
                }
                if (onRequest && i == 3)
                {
                    writer.NextFeedbackRequest = new(5, timed);
                }
                byte[] wire = new byte[writer.HeaderBytes + 1];
                Assert.Equal(wire.Length, writer.WritePacket([(byte)i], unchecked(uint.MaxValue - 79 + (uint)i * 160), false, wire));
                packets[i] = wire;
            }
            return packets;
        }

        private static void Verify(ReadOnlySpan<byte> data, bool timed)
        {
            Assert.True(RtcpPacket.TryRead(data, out RtcpPacket first));
            uint reporter = Assert.IsType<uint>(first.Reporter);
            Assert.NotEqual(42u, reporter);
            Assert.True(RtcpPacket.TryRead(data[first.Length..], out RtcpPacket description));
            Assert.True(description.TryGetCanonicalName(reporter, out ReadOnlySpan<byte> name));
            Assert.Equal(16, name.Length);
            Assert.True(RtcpPacket.TryRead(data[(first.Length + description.Length)..], out RtcpPacket last));
            Assert.True(last.TryGetTransportFeedback(out RtcpTransportFeedback feedback, timed));
            Assert.Equal(reporter, feedback.SenderSource);
            Assert.Equal(42u, feedback.MediaSource);
            Assert.Equal(65534, feedback.BaseSequence);
            Assert.Equal(5, feedback.StatusCount);
            foreach (RtcpTransportStatus status in feedback)
            {
                Assert.Equal(status.Sequence != 65535, status.Received);
                Assert.Equal(timed && status.Received, status.DeltaTicks.HasValue);
            }
        }
    }
}
