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
        public static async Task ServeAsync(TcpListener listener, RtspTransport transport, G726Configuration configuration,
            byte[] coded, CancellationToken cancellationToken)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(cancellationToken);
            await using NetworkStream stream = client.GetStream();
            using StreamReader requests = new(stream, Encoding.ASCII, leaveOpen: true);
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
                    track = address + "track/audio";
                    string encoding = configuration.Packing == G726Packing.LeastSignificantFirst ? "G726" : "AAL2-G726";
                    string sdp = FormattableString.Invariant($"v=0\r\ns=Audio\r\na=control:*\r\nm=audio 0 RTP/AVP 96\r\na=fmtp:96 ptime=20\r\na=rtpmap:96 {encoding}-{configuration.BitRate / 1000}/8000\r\na=control:track/audio\r\n");
                    await WriteResponseAsync(stream, sequence,
                        $"Content-Base: {address}\r\nContent-Type: application/sdp\r\n", sdp, cancellationToken);
                }
                else if (request[0] == "SETUP")
                {
                    Assert.Equal(track, request[1]);
                    string reply;
                    if (transport == RtspTransport.InterleavedTcp)
                    {
                        Assert.Contains("interleaved=0-1", headers["Transport"], StringComparison.Ordinal);
                        reply = "RTP/AVP/TCP;unicast;interleaved=12-13";
                    }
                    else
                    {
                        string ports = headers["Transport"].Split("client_port=", StringSplitOptions.None)[1];
                        clientMedia = int.Parse(ports.AsSpan(0, ports.IndexOf('-')), CultureInfo.InvariantCulture);
                        int rtp = ((IPEndPoint)media.Client.LocalEndPoint!).Port;
                        int rtcp = ((IPEndPoint)control.Client.LocalEndPoint!).Port;
                        reply = FormattableString.Invariant($"RTP/AVP;unicast;client_port={ports};server_port={rtp}-{rtcp}");
                    }
                    await WriteResponseAsync(stream, sequence, $"Session: audio;timeout=30\r\nTransport: {reply}\r\n", "", cancellationToken);
                }
                else
                {
                    Assert.Equal("PLAY", request[0]);
                    Assert.Equal(address, request[1]);
                    Assert.Equal("audio", headers["Session"]);
                    await WriteResponseAsync(stream, sequence,
                        FormattableString.Invariant($"Session: audio\r\nRTP-Info: url={track};seq=65534;rtptime={uint.MaxValue - 79}\r\n"),
                        "", cancellationToken);
                }
            }

            int bytes = configuration.GetPayloadSize(160);
            int packets = coded.Length / bytes;
            for (int order = 0; order < packets; order++)
            {
                int i = transport == RtspTransport.UnicastUdp && order is 1 or 2 ? 3 - order : order;
                byte[] packet = new byte[12 + bytes];
                packet[0] = 0x80;
                packet[1] = 96;
                BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), unchecked((ushort)(65534 + i)));
                BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), unchecked(uint.MaxValue - 79u + (uint)i * 160));
                BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), 42);
                coded.AsSpan(i * bytes, bytes).CopyTo(packet.AsSpan(12));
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

            Assert.Null(await requests.ReadLineAsync(cancellationToken));
        }

        private static async ValueTask WriteResponseAsync(NetworkStream stream, int sequence, string headers, string body,
            CancellationToken cancellationToken)
        {
            byte[] data = Encoding.ASCII.GetBytes(FormattableString.Invariant(
                $"RTSP/1.0 200 OK\r\nCSeq: {sequence}\r\n{headers}Content-Length: {Encoding.ASCII.GetByteCount(body)}\r\n\r\n{body}"));
            await stream.WriteAsync(data.AsMemory(0, 11), cancellationToken);
            await stream.WriteAsync(data.AsMemory(11), cancellationToken);
        }
    }
}
