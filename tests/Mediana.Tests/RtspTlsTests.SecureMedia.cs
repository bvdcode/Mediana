// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public partial class RtspTlsTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AuthenticatesInterleavedDataAndReceiverReports(bool answerInSetup)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(12));
            using X509Certificate2 camera = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = SecureStreamAsync(listener, camera, answerInSetup, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { ServerCertificateSha256 = camera.GetCertHashString(HashAlgorithmName.SHA256) };
            await using (RtspReader reader = await RtspReader.OpenAsync(Address(listener), allocator, options, timeout.Token))
            {
                for (int index = 0; index < 3; index++)
                {
                    using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                    Assert.Equal(index, packet.PresentationTime?.Value);
                    Assert.Equal((byte)(index + 20), Assert.Single(packet.Data.ToArray()));
                }
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task PlainRtspNeverExchangesUnprotectedSessionKeys()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/media");
            MediaBufferAllocator allocator = new(512 * 1024);
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, cancellationToken: timeout.Token).AsTask();
            using TcpClient socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream stream = socket.GetStream();
            using StreamReader input = new(stream, Encoding.ASCII, leaveOpen: true);
            await ReadRequestAsync(input, "DESCRIBE", timeout.Token);
            await DescribeSecureAsync(stream, address, string.Empty, timeout.Token);
            await Assert.ThrowsAsync<NotSupportedException>(() => opening);
            Assert.Null(await input.ReadLineAsync(timeout.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(8)]
        [InlineData(54)]
        [InlineData(78)]
        [InlineData(81)]
        [InlineData(114)]
        public async Task InvalidKeyOrPolicyAbortsBeforePlay(int offset)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using X509Certificate2 camera = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = Address(listener);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { ServerCertificateSha256 = camera.GetCertHashString(HashAlgorithmName.SHA256) };
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, timeout.Token).AsTask();
            using TcpClient socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using SslStream stream = new(socket.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = camera }, timeout.Token);
            using StreamReader input = new(stream, Encoding.ASCII, leaveOpen: true);
            await ReadRequestAsync(input, "DESCRIBE", timeout.Token);
            await DescribeSecureAsync(stream, address, string.Empty, timeout.Token);
            await ReadRequestAsync(input, "SETUP", timeout.Token);
            byte[] message = KeyMessage();
            message[offset] ^= 1;
            await AnswerSetupAsync(stream, address, Convert.ToBase64String(message), timeout.Token);
            Exception? error = await Record.ExceptionAsync(async () => await opening);
            Assert.True(error is InvalidDataException or NotSupportedException, error?.Message);
            Assert.Null(await input.ReadLineAsync(timeout.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] KeyMessage()
        {
            byte[] message = Convert.FromHexString(
                "01000500010203040100000000002A00000000" +
                "0B00E2000000000000000A10000102030405060708090A0B0C0D0E0F" +
                "01000000180001010101100201010301140701010801010A01010B010A" +
                "000000220020001E" + new string('0', 62));
            RandomNumberGenerator.Fill(message.AsSpan(84, 30));
            return message;
        }

        private static async Task<string?> ReadRequestAsync(StreamReader input, string method, CancellationToken token)
        {
            Assert.StartsWith(method + " ", await input.ReadLineAsync(token), StringComparison.Ordinal);
            string? key = null;
            while (await input.ReadLineAsync(token) is { Length: > 0 } line)
            {
                if (line.StartsWith("KeyMgmt: ", StringComparison.Ordinal))
                {
                    int start = line.IndexOf("data=\"", StringComparison.Ordinal);
                    Assert.True(start > 0);
                    key = line[(start + 6)..^1];
                }
            }
            return key;
        }

        private static ValueTask DescribeSecureAsync(Stream stream, Uri address, string offer, CancellationToken token)
        {
            string description = $"v=0\r\ns=Media\r\na=control:*\r\nm=audio 0 RTP/SAVP 96\r\na=rtpmap:96 PCMU/8000\r\na=control:track\r\n{offer}";
            string response = FormattableString.Invariant(
                $"RTSP/1.0 200 OK\r\nCSeq: 1\r\nContent-Base: {address}/\r\nContent-Length: {description.Length}\r\n\r\n{description}");
            return stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        }

        private static ValueTask AnswerSetupAsync(Stream stream, Uri address, string? message, CancellationToken token)
        {
            string header = message is null ? string.Empty : $"KeyMgmt: prot=mikey;uri=\"{address}/track\";data=\"{message}\"\r\n";
            string response = $"RTSP/1.0 200 OK\r\nCSeq: 2\r\nSession: media\r\nTransport: RTP/SAVP/TCP;unicast;interleaved=0-1\r\n{header}\r\n";
            return stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
        }

        private static async Task SecureStreamAsync(TcpListener listener, X509Certificate2 camera, bool answerInSetup, CancellationToken token)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(token);
            await using SslStream stream = new(client.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = camera }, token);
            using StreamReader requests = new(stream, Encoding.ASCII, leaveOpen: true);
            Uri address = Address(listener);
            await ReadRequestAsync(requests, "DESCRIBE", token);
            byte[] key = KeyMessage();
            string offer = answerInSetup ? string.Empty : $"a=key-mgmt:mikey {Convert.ToBase64String(key)}\r\n";
            await DescribeSecureAsync(stream, address, offer, token);
            string request = Assert.IsType<string>(await ReadRequestAsync(requests, "SETUP", token));
            byte[] remote = Convert.FromBase64String(request);
            uint source = BinaryPrimitives.ReadUInt32BigEndian(remote.AsSpan(11));
            using SrtpReceiver receiver = new(source, remote.AsSpan(84, 16), remote.AsSpan(100, 14));
            using SrtpSender sender = new(42, key.AsSpan(84, 16), key.AsSpan(100, 14));
            await AnswerSetupAsync(stream, address, answerInSetup ? Convert.ToBase64String(key) : null, token);
            await ReadRequestAsync(requests, "PLAY", token);
            await stream.WriteAsync("RTSP/1.0 200 OK\r\nCSeq: 3\r\nSession: media\r\n\r\n"u8.ToArray(), token);
            for (int i = 0; i < 3; i++)
            {
                byte[] packet = RtspTestPeer.Packet(i, (uint)i, false, [(byte)(20 + i)]);
                byte[] wire = new byte[4 + packet.Length + SrtpSender.RtpOverhead];
                wire[0] = (byte)'$';
                packet.CopyTo(wire, 4);
                int size = sender.ProtectRtp(wire.AsSpan(4), packet.Length);
                BinaryPrimitives.WriteUInt16BigEndian(wire.AsSpan(2), (ushort)size);
                wire[^1] ^= 1;
                await stream.WriteAsync(wire, token);
                wire[^1] ^= 1;
                await stream.WriteAsync(wire, token);
                await stream.WriteAsync(wire, token);
            }
            byte[] header = new byte[4];
            await stream.ReadExactlyAsync(header, token);
            Assert.Equal(1, header[1]);
            byte[] report = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2))];
            await stream.ReadExactlyAsync(report, token);
            Assert.True(receiver.TryUnprotectRtcp(report, out int length));
            Assert.True(length >= 32);
            Assert.Equal(201, report[1]);
            byte[] bye = new byte[4 + 8 + SrtpSender.RtcpOverhead];
            new byte[] { 36, 1, 0, 0, 0x81, 203, 0, 1, 0, 0, 0, 42 }.CopyTo(bye, 0);
            bye[3] = (byte)sender.ProtectRtcp(bye.AsSpan(4), 8);
            await stream.WriteAsync(bye, token);
        }
    }
}
