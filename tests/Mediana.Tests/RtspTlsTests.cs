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
        [Fact]
        public async Task TrustedCameraStreamsInterleavedMediaAndGoodbyeOverTls()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using X509Certificate2 camera = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = StreamAsync(listener, camera, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new()
            {
                ServerCertificateSha256 = BitConverter.ToString(camera.GetCertHash(HashAlgorithmName.SHA256)).Replace('-', ':')
            };
            await using (RtspReader reader = await RtspReader.OpenAsync(Address(listener), allocator, options, timeout.Token))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                using MediaPacket next = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(new byte[] { 12, 34 }, first.Data.ToArray());
                Assert.Equal(new byte[] { 56, 78 }, next.Data.ToArray());
                Assert.Equal(0, first.PresentationTime?.Value);
                Assert.Equal(2, next.PresentationTime?.Value);
                Assert.Null(await reader.ReadPacketAsync(timeout.Token));
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task RejectsUntrustedCameraBeforeSendingControlRequests(bool pinOtherCertificate)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using X509Certificate2 camera = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { ServerCertificateSha256 = pinOtherCertificate ? new string('0', 64) : null };
            Task<RtspReader> opening = RtspReader.OpenAsync(Address(listener), allocator, options, timeout.Token).AsTask();
            using TcpClient client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using SslStream tls = new(client.GetStream());
            Exception? refusal = await Record.ExceptionAsync(async () =>
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = camera }, timeout.Token);
                Assert.Equal(0, await tls.ReadAsync(new byte[1], timeout.Token));
            });
            Assert.True(refusal is null or AuthenticationException or IOException, refusal?.Message);
            await Assert.ThrowsAsync<AuthenticationException>(() => opening);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RejectsPlainControlRedirectOnTheSameHostAndPort()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using X509Certificate2 camera = CreateCertificate();
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = Address(listener);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { ServerCertificateSha256 = camera.GetCertHashString(HashAlgorithmName.SHA256) };
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, timeout.Token).AsTask();
            using TcpClient client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using SslStream tls = new(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = camera }, timeout.Token);
            using StreamReader requests = new(tls, Encoding.ASCII, leaveOpen: true);
            Assert.Equal($"DESCRIBE {address} RTSP/1.0", await requests.ReadLineAsync(timeout.Token));
            while (await requests.ReadLineAsync(timeout.Token) is { Length: > 0 }) { }
            const string description = "v=0\r\ns=Media\r\nm=audio 0 RTP/AVP 0\r\na=control:audio\r\n";
            string response = FormattableString.Invariant(
                $"RTSP/1.0 200 OK\r\nCSeq: 1\r\nContent-Base: rtsp://{address.Authority}/\r\nContent-Length: {description.Length}\r\n\r\n{description}");
            await tls.WriteAsync(Encoding.ASCII.GetBytes(response), timeout.Token);
            await Assert.ThrowsAsync<NotSupportedException>(() => opening);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task EnforcesTlsSettingsBeforeConnecting()
        {
            Uri plain = new("rtsp://127.0.0.1/");
            Uri secure = new("rtsps://127.0.0.1/");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions udp = new() { Transport = RtspTransport.UnicastUdp };
            RtspReaderOptions pin = new() { ServerCertificateSha256 = new string('f', 64) };
            RtspReaderOptions badPin = new() { ServerCertificateSha256 = new string('x', 64) };
            await Assert.ThrowsAsync<ArgumentException>(() => RtspReader.OpenAsync(plain, allocator, pin).AsTask());
            await Assert.ThrowsAsync<ArgumentException>(() => RtspReader.OpenAsync(secure, allocator, badPin).AsTask());
            await Assert.ThrowsAsync<NotSupportedException>(() => RtspReader.OpenAsync(secure, allocator, udp).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task StreamAsync(TcpListener listener, X509Certificate2 camera, CancellationToken token)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(token);
            await using SslStream tls = new(client.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = camera }, token);
            byte[][] packets = [RtspTestPeer.Packet(0, 0, false, [12, 34]), RtspTestPeer.Packet(1, 2, false, [56, 78])];
            await RtspTestPeer.ServeAsync(tls, RtspTransport.InterleavedTcp, "audio",
                "m=audio 0 RTP/AVP 96\r\na=rtpmap:96 PCMU/8000", packets, token, sendGoodbye: true);
        }

        private static Uri Address(TcpListener listener) => new($"rtsps://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");

        private static X509Certificate2 CreateCertificate()
        {
            using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            CertificateRequest request = new("CN=Camera", key, HashAlgorithmName.SHA256);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            using X509Certificate2 certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(10));
            // Schannel needs a server key in the platform key store for the TLS handshake.
            byte[] pkcs12 = certificate.Export(X509ContentType.Pkcs12);
            try
            {
                return X509CertificateLoader.LoadPkcs12(pkcs12, null);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pkcs12);
            }
        }
    }
}
