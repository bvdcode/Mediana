// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspFeedbackTests
    {
        private const string Payload = "\r\na=rtpmap:96 PCMU/8000\r\na=rtcp-fb:";
        private const string Repair = "\r\na=rtpmap:97 rtx/8000\r\na=fmtp:97 apt=96";

        [Theory]
        [InlineData("96", false, false)]
        [InlineData("*", true, true)]
        [InlineData("96", true, false)]
        public async Task RepairsMissingSequencesAcrossWrapAndSeparatesWireStatistics(string target, bool rtx, bool signal)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            string description = "m=audio 0 RTP/AVPF 96" + (rtx ? " 97" : "") + Payload + target + " nack";
            if (rtx)
            {
                description += Repair;
                if (signal)
                {
                    description += "\r\na=ssrc-group:FID 42 43";
                }
            }

            byte[] a = RtspTestPeer.Packet(0, 0, false, [0]);
            byte[] b = RtspTestPeer.Packet(1, 160, false, [1]);
            byte[] c = RtspTestPeer.Packet(2, 320, false, [2]);
            byte[] d = RtspTestPeer.Packet(3, 480, false, [3]);
            byte[] e = RtspTestPeer.Packet(4, 640, false, [4]);
            byte[] f = RtspTestPeer.Packet(5, 800, false, [5]);
            List<byte[]> replies = [];
            if (rtx)
            {
                RtpPacketWriter writer = new(97, 43, 90);
                replies.Add(Wrap(new(97, 44, 80), RtspTestPeer.Packet(signal ? 1 : 6, 160, false, [255])));
                replies.Add(Wrap(writer, e));
                replies.Add(Wrap(writer, c));
                replies.Add(Wrap(new(97, 45, 70), RtspTestPeer.Packet(1, 160, false, [254])));
                replies.Add(Wrap(writer, b));
            }
            else
            {
                replies.Add(e);
                replies.Add(c);
                replies.Add(b);
            }

            Task<byte[]?> server = RtspTestPeer.ServeAsync(listener, RtspTransport.UnicastUdp, "audio", description, [a, f, d],
                timeout.Token, expectReport: true, repairs: replies);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator memory = new(512 * 1024);
            RtspReaderOptions options = new()
            {
                Transport = RtspTransport.UnicastUdp,
                UdpReorderDelay = TimeSpan.FromSeconds(1),
                UdpNackDelay = TimeSpan.FromMilliseconds(10)
            };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, memory, options, timeout.Token))
            {
                for (int i = 0; i < 6; i++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(i, packet.Data.Span[0]);
                    Assert.Equal(160L * i, packet.PresentationTime?.Value);
                }
                RtspReceptionInfo info = Assert.IsType<RtspReceptionInfo>(reader.GetReceptionInfo(0));
                Assert.Equal(rtx ? 3 : 0, info.Reception.CumulativeLost);
                if (rtx)
                {
                    RtcpReceptionReport repair = Assert.IsType<RtcpReceptionReport>(info.Retransmission);
                    Assert.Equal(43u, repair.SynchronizationSource);
                    Assert.Equal(92u, repair.ExtendedHighestSequence);
                    Assert.Equal(0, repair.CumulativeLost);
                }
                else
                {
                    Assert.Null(info.Retransmission);
                }
            }
            byte[] report = Assert.IsType<byte[]>(await server);
            Assert.Equal(76, report.Length);
            uint reporter = BinaryPrimitives.ReadUInt32BigEndian(report.AsSpan(4));
            Assert.Equal(reporter, BinaryPrimitives.ReadUInt32BigEndian(report.AsSpan(36)));
            Assert.Equal(reporter, BinaryPrimitives.ReadUInt32BigEndian(report.AsSpan(64)));
            Assert.Equal("81CD0003", Convert.ToHexString(report.AsSpan(60, 4)));
            Assert.Equal("0000002AFFFF0005", Convert.ToHexString(report.AsSpan(68)));
            Assert.Equal(0, memory.AllocatedBytes);
        }

        [Theory]
        [InlineData("RTP/AVP", "96 nack", true)]
        [InlineData("RTP/AVPF", "96 nack pli", true)]
        [InlineData("RTP/AVPF", "97 nack", true)]
        [InlineData("RTP/AVPF", "* nack", false)]
        public async Task DoesNotSendUnnegotiatedOrDisabledNacks(string profile, string attribute, bool reports)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            string description = $"m=audio 0 {profile} 96" + Payload + attribute;
            byte[] a = RtspTestPeer.Packet(0, 0, false, [0]);
            byte[] c = RtspTestPeer.Packet(2, 320, false, [2]);
            Task<byte[]?> server = RtspTestPeer.ServeAsync(listener, RtspTransport.UnicastUdp, "audio", description, [a, c], timeout.Token);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator memory = new(512 * 1024);
            RtspReaderOptions options = new() { Transport = RtspTransport.UnicastUdp, SendReceiverReports = reports };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, memory, options, timeout.Token))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                using MediaPacket next = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(320, next.PresentationTime?.Value);
            }
            Assert.Null(await server);
            Assert.Equal(0, memory.AllocatedBytes);
        }

        private static byte[] Wrap(RtpPacketWriter writer, byte[] original)
        {
            byte[] result = new byte[original.Length + 2];
            Assert.Equal(result.Length, writer.WriteRetransmission(original, result));
            return result;
        }
    }
}
