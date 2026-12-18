// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    internal static class RtspTestPeer
    {
        public static RtspReaderOptions ReorderedPlayback(RtspTransport transport) => new()
        {
            Transport = transport,
            UdpReorderDelay = TimeSpan.FromSeconds(2)
        };

        public static Task ServeAsync(TcpListener listener, RtspTransport transport, G726Configuration configuration,
            byte[] coded, CancellationToken cancellationToken)
        {
            string encoding = configuration.Packing == G726Packing.LeastSignificantFirst ? "G726" : "AAL2-G726";
            string media = FormattableString.Invariant($"m=audio 0 RTP/AVP 96\r\na=fmtp:96 ptime=20\r\na=rtpmap:96 {encoding}-{configuration.BitRate / 1000}/8000");
            int bytes = configuration.GetPayloadSize(160);
            List<byte[]> packets = [];
            for (int i = 0; i < coded.Length / bytes; i++)
            {
                packets.Add(Packet(i, (uint)i * 160, false, coded.AsSpan(i * bytes, bytes)));
            }
            return ServeAsync(listener, transport, "audio", media, packets, cancellationToken);
        }

        public static byte[] Packet(int index, uint offset, bool marker, ReadOnlySpan<byte> payload)
        {
            byte[] packet = new byte[12 + payload.Length];
            packet[0] = 0x80;
            packet[1] = (byte)(96 | (marker ? 0x80 : 0));
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), unchecked((ushort)(65534 + index)));
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), unchecked(uint.MaxValue - 79u + offset));
            BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), 42);
            payload.CopyTo(packet.AsSpan(12));
            return packet;
        }

        public static async Task<byte[]?> ServeAsync(TcpListener listener, RtspTransport transport, string trackName,
            string description, IReadOnlyList<byte[]> packets, CancellationToken cancellationToken, bool sendGoodbye = false,
            bool announceTimestamp = true, byte[]? initialControl = null, bool expectReport = false,
            IReadOnlyList<byte[]>? repairs = null)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(cancellationToken);
            await using NetworkStream stream = client.GetStream();
            return await ServeAsync(stream, transport, trackName, description, packets, cancellationToken,
                sendGoodbye, announceTimestamp, initialControl, expectReport, repairs);
        }

        public static async Task<byte[]?> ServeAsync(Stream stream, RtspTransport transport, string trackName,
            string description, IReadOnlyList<byte[]> packets, CancellationToken cancellationToken, bool sendGoodbye = false,
            bool announceTimestamp = true, byte[]? initialControl = null, bool expectReport = false,
            IReadOnlyList<byte[]>? repairs = null, Stream? requestStream = null)
        {
            requestStream ??= stream;
            using StreamReader requests = new(requestStream, Encoding.ASCII, leaveOpen: true);
            using UdpClient media = new(new IPEndPoint(IPAddress.Loopback, 0));
            using UdpClient control = new(new IPEndPoint(IPAddress.Loopback, 0));
            int clientMedia = 0;
            string? address = null;
            string? track = null;
            for (int sequence = 1; sequence <= 3; sequence++)
            {
                string[] request = (await requests.ReadLineAsync(cancellationToken) ?? throw new EndOfStreamException()).Split(' ');
                Assert.Equal("RTSP/1.0", request[2]);
                Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
                while (await requests.ReadLineAsync(cancellationToken) is string line && line.Length != 0)
                {
                    int colon = line.IndexOf(':');
                    headers.Add(line[..colon], line[(colon + 1)..].Trim());
                }
                Assert.Equal(sequence.ToString(CultureInfo.InvariantCulture), headers["CSeq"]);

                if (request[0] == "DESCRIBE")
                {
                    address = request[1] + "/";
                    track = address + "track/" + trackName;
                    string sdp = $"v=0\r\ns=Media\r\na=control:*\r\n{description}\r\na=control:track/{trackName}\r\n";
                    await WriteResponseAsync(stream, sequence,
                        $"Content-Base: {address}\r\nContent-Type: application/sdp\r\n", sdp, cancellationToken);
                }
                else if (request[0] == "SETUP")
                {
                    Assert.Equal(track, request[1]);
                    string profile = description.Contains(" RTP/AVPF ", StringComparison.Ordinal) ? "RTP/AVPF" : "RTP/AVP";
                    Assert.StartsWith(profile, headers["Transport"], StringComparison.Ordinal);
                    string reply;
                    if (transport == RtspTransport.InterleavedTcp)
                    {
                        Assert.Contains("interleaved=0-1", headers["Transport"], StringComparison.Ordinal);
                        reply = $"{profile}/TCP;unicast;interleaved=12-13";
                    }
                    else
                    {
                        string ports = headers["Transport"].Split("client_port=", StringSplitOptions.None)[1];
                        clientMedia = int.Parse(ports.AsSpan(0, ports.IndexOf('-')), CultureInfo.InvariantCulture);
                        int rtp = ((IPEndPoint)media.Client.LocalEndPoint!).Port;
                        int rtcp = ((IPEndPoint)control.Client.LocalEndPoint!).Port;
                        reply = FormattableString.Invariant($"{profile};unicast;client_port={ports};server_port={rtp}-{rtcp}");
                    }
                    await WriteResponseAsync(stream, sequence, $"Session: media;timeout=30\r\nTransport: {reply}\r\n", "", cancellationToken);
                }
                else
                {
                    Assert.Equal("PLAY", request[0]);
                    Assert.Equal(address, request[1]);
                    Assert.Equal("media", headers["Session"]);
                    string clock = announceTimestamp ? FormattableString.Invariant($";rtptime={uint.MaxValue - 79}") : "";
                    await WriteResponseAsync(stream, sequence, $"Session: media\r\nRTP-Info: url={track};seq=65534{clock}\r\n",
                        "", cancellationToken);
                }
            }

            async Task SendControlAsync(byte[] data)
            {
                if (transport == RtspTransport.InterleavedTcp)
                {
                    byte[] framing = [(byte)'$', 13, (byte)(data.Length >> 8), (byte)data.Length];
                    await stream.WriteAsync(framing, cancellationToken);
                    await stream.WriteAsync(data, cancellationToken);
                }
                else
                {
                    await control.SendAsync(data, new IPEndPoint(IPAddress.Loopback, clientMedia + 1), cancellationToken);
                }
            }

            if (initialControl is not null)
            {
                await SendControlAsync(initialControl);
            }

            for (int order = 0; order < packets.Count; order++)
            {
                int i = transport == RtspTransport.UnicastUdp && packets.Count >= 3 && order is 1 or 2 ? 3 - order : order;
                byte[] packet = packets[i];
                if (transport == RtspTransport.InterleavedTcp)
                {
                    byte[] framing = [(byte)'$', 12, (byte)(packet.Length >> 8), (byte)packet.Length];
                    await stream.WriteAsync(framing, cancellationToken);
                    await stream.WriteAsync(packet, cancellationToken);
                }
                else
                {
                    await media.SendAsync(packet, new IPEndPoint(IPAddress.Loopback, clientMedia), cancellationToken);
                }
            }

            byte[]? report = null;
            if (expectReport)
            {
                if (transport == RtspTransport.InterleavedTcp)
                {
                    byte[] header = new byte[4];
                    await requestStream.ReadExactlyAsync(header, cancellationToken);
                    Assert.Equal((byte)'$', header[0]);
                    Assert.Equal(13, header[1]);
                    report = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2))];
                    await requestStream.ReadExactlyAsync(report, cancellationToken);
                }
                else
                {
                    UdpReceiveResult reply = await control.ReceiveAsync(cancellationToken);
                    Assert.Equal(clientMedia + 1, reply.RemoteEndPoint.Port);
                    report = reply.Buffer;
                    if (repairs is not null)
                    {
                        foreach (byte[] repair in repairs)
                        {
                            await media.SendAsync(repair, new IPEndPoint(IPAddress.Loopback, clientMedia), cancellationToken);
                        }
                    }
                }
            }
            if (sendGoodbye)
            {
                await SendControlAsync([0x81, 203, 0, 1, 0, 0, 0, 42]);
            }
            Assert.Null(await requests.ReadLineAsync(cancellationToken));
            if (!expectReport && transport == RtspTransport.UnicastUdp && control.Available > 0)
            {
                report = (await control.ReceiveAsync(cancellationToken)).Buffer;
            }
            return report;
        }

        public static async Task ServeTwoTracksAsync(TcpListener listener, bool failSetup, CancellationToken token)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(token);
            await using NetworkStream stream = client.GetStream();
            using StreamReader requests = new(stream, Encoding.ASCII, leaveOpen: true);
            const string description = "v=0\r\ns=Media\r\na=control:*\r\n" +
                "m=audio 0 RTP/AVP 0\r\na=control:first\r\nm=audio 0 RTP/AVP 0\r\na=control:second\r\n";
            const string session = "Session: media\r\n";
            await ReplyAsync("DESCRIBE", 1, "Content-Type: application/sdp\r\n", description);
            await ReplyAsync("SETUP", 2, session + "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
            await ReplyAsync("SETUP", 3, failSetup ? session : session + "Transport: RTP/AVP/TCP;unicast;interleaved=2-3\r\n");
            if (!failSetup)
            {
                await ReplyAsync("PLAY", 4, session);
            }
            Assert.Null(await requests.ReadLineAsync(token));

            async Task ReplyAsync(string method, int sequence, string headers, string body = "")
            {
                Assert.StartsWith(method + " ", await requests.ReadLineAsync(token), StringComparison.Ordinal);
                while (await requests.ReadLineAsync(token) is { Length: > 0 }) { }
                await WriteResponseAsync(stream, sequence, headers, body, token);
            }
        }

        private static async ValueTask WriteResponseAsync(Stream stream, int sequence, string headers, string body,
            CancellationToken cancellationToken)
        {
            byte[] data = Encoding.ASCII.GetBytes(FormattableString.Invariant(
                $"RTSP/1.0 200 OK\r\nCSeq: {sequence}\r\n{headers}Content-Length: {Encoding.ASCII.GetByteCount(body)}\r\n\r\n{body}"));
            await stream.WriteAsync(data.AsMemory(0, 11), cancellationToken);
            await stream.WriteAsync(data.AsMemory(11), cancellationToken);
        }
    }
}
