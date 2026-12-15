// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public partial class RtspTlsTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task HttpTunnelPairsBothDirectionsAndCarriesReceiverReports(bool secure, bool acknowledgePost)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using X509Certificate2? camera = secure ? CreateCertificate() : null;
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new UriBuilder(Address(listener)) { Scheme = secure ? "rtsps" : "rtsp", Path = "/a b" }.Uri;
            Task server = ServeTunnelAsync(listener, address, camera, acknowledgePost, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new()
            {
                Transport = RtspTransport.HttpTunnel,
                ServerCertificateSha256 = camera?.GetCertHashString(HashAlgorithmName.SHA256)
            };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token))
            {
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(new byte[] { 21, 37 }, packet.Data.ToArray());
                Assert.Equal(0, packet.PresentationTime?.Value);
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("HTTP/1.1 302 Found\r\nLocation: http://example.invalid/", typeof(RtspRequestException))]
        [InlineData("HTTP/1.0 401 Unauthorized", typeof(RtspRequestException))]
        [InlineData("HTTP/1.1 200 OK\r\nContent-Type: text/html", typeof(InvalidDataException))]
        [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked", typeof(NotSupportedException))]
        [InlineData("RTSP/1.0 200 OK", typeof(InvalidDataException))]
        public async Task BadHttpResponseClosesGetBeforePosting(string response, Type failure)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new UriBuilder(Address(listener)) { Scheme = "rtsp", Query = "channel=a%20b&track=2" }.Uri;
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Transport = RtspTransport.HttpTunnel, Credentials = new NetworkCredential("user", "") };
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, timeout.Token).AsTask();
            using TcpClient client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream stream = client.GetStream();
            await ReadTunnelRequestAsync(stream, "GET", address, timeout.Token);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response + "\r\n\r\n"), timeout.Token);
            await Assert.ThrowsAsync(failure, () => opening);
            Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
            Assert.False(listener.Pending());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task CancelledTunnelHandshakeReturnsAllBuffers()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using CancellationTokenSource request = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new UriBuilder(Address(listener)) { Scheme = "rtsp" }.Uri;
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Transport = RtspTransport.HttpTunnel };
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, request.Token).AsTask();
            using TcpClient client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream stream = client.GetStream();
            await ReadTunnelRequestAsync(stream, "GET", address, timeout.Token);
            await stream.WriteAsync("HTTP/1.0 200"u8.ToArray(), timeout.Token);
            await request.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
            Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task HttpsTunnelChecksTheCertificateOnTheSecondConnection()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using X509Certificate2 camera = CreateCertificate();
            using X509Certificate2 other = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = Address(listener);
            RtspReaderOptions options = new()
            {
                Transport = RtspTransport.HttpTunnel,
                ServerCertificateSha256 = camera.GetCertHashString(HashAlgorithmName.SHA256)
            };
            MediaBufferAllocator allocator = new(512 * 1024);
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, timeout.Token).AsTask();
            using TcpClient get = await listener.AcceptTcpClientAsync(timeout.Token);
            await using Stream incoming = await TunnelStreamAsync(get, camera, timeout.Token);
            await ReadTunnelRequestAsync(incoming, "GET", address, timeout.Token);
            await incoming.WriteAsync("HTTP/1.0 200 OK\r\n\r\n"u8.ToArray(), timeout.Token);
            using TcpClient post = await listener.AcceptTcpClientAsync(timeout.Token);
            Exception? refusal = await Record.ExceptionAsync(async () =>
            {
                await using Stream outgoing = await TunnelStreamAsync(post, other, timeout.Token);
                Assert.Equal(0, await outgoing.ReadAsync(new byte[1], timeout.Token));
            });
            Assert.True(refusal is null or AuthenticationException or IOException, refusal?.Message);
            await Assert.ThrowsAsync<AuthenticationException>(() => opening);
            Assert.Equal(0, await incoming.ReadAsync(new byte[1], timeout.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task ServeTunnelAsync(TcpListener listener, Uri address, X509Certificate2? camera,
            bool acknowledgePost, CancellationToken token)
        {
            using TcpClient get = await listener.AcceptTcpClientAsync(token);
            await using Stream incoming = await TunnelStreamAsync(get, camera, token);
            string cookie = await ReadTunnelRequestAsync(incoming, "GET", address, token);
            await incoming.WriteAsync("HTTP/1.1 200 OK\r\nContent-Ty"u8.ToArray(), token);
            await incoming.WriteAsync("pe: application/x-rtsp-tunnelled\r\n\r\n"u8.ToArray(), token);
            using TcpClient post = await listener.AcceptTcpClientAsync(token);
            await using Stream outgoing = await TunnelStreamAsync(post, camera, token);
            Assert.Equal(cookie, await ReadTunnelRequestAsync(outgoing, "POST", address, token));
            if (acknowledgePost)
            {
                await outgoing.WriteAsync("HTTP/1.0 200 OK\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
            }
            using FromBase64Transform transform = new();
            await using CryptoStream decoded = new(outgoing, transform, CryptoStreamMode.Read, leaveOpen: true);
            byte[] packet = RtspTestPeer.Packet(0, 0, false, [21, 37]);
            byte[]? report = await RtspTestPeer.ServeAsync(incoming, RtspTransport.InterleavedTcp, "audio",
                "m=audio 0 RTP/AVP 96\r\na=rtpmap:96 PCMU/8000", [packet], token, sendGoodbye: true, expectReport: true,
                requestStream: decoded);
            Assert.NotNull(report);
            Assert.Equal(201, report[1]);
            Assert.Equal(0, await incoming.ReadAsync(new byte[1], token));
        }

        private static async Task<Stream> TunnelStreamAsync(TcpClient client, X509Certificate2? certificate, CancellationToken token)
        {
            if (certificate is null)
            {
                return client.GetStream();
            }
            SslStream tls = new(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
            return tls;
        }

        private static async Task<string> ReadTunnelRequestAsync(Stream stream, string method, Uri address, CancellationToken token)
        {
            List<byte> header = [];
            byte[] single = new byte[1];
            while (header.Count < 4 || header[^4] != 13 || header[^3] != 10 || header[^2] != 13 || header[^1] != 10)
            {
                await stream.ReadExactlyAsync(single, token);
                header.Add(single[0]);
            }
            string[] lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal($"{method} {address.PathAndQuery} HTTP/1.0", lines[0]);
            Assert.Contains($"Host: {address.Authority}", lines);
            Assert.DoesNotContain(lines, line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase));
            string cookie = Assert.Single(lines, line => line.StartsWith("x-sessioncookie: ", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(22, cookie.Split(' ')[1].Length);
            if (method == "POST")
            {
                Assert.Contains("Content-Type: application/x-rtsp-tunnelled", lines);
                Assert.Contains("Content-Length: 32767", lines);
            }
            else
            {
                Assert.Contains("Accept: application/x-rtsp-tunnelled", lines);
            }
            return cookie;
        }
    }
}
