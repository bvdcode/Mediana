// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspAuthenticationTests
    {
        [Theory]
        [InlineData("MD5", null, false)]
        [InlineData("MD5", "auth", false)]
        [InlineData("MD5-sess", "auth", false)]
        [InlineData("SHA-256", "auth", true)]
        [InlineData("SHA-256-sess", "auth-int", false)]
        public async Task DigestBindsEachRequestToItsTargetAndRenewsStaleNonces(string algorithm, string? quality, bool userHash)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera%20one");
            NetworkCredential credential = new("camera", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
            Task server = ServeAsync(listener, address, credential, algorithm, quality, userHash, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Credentials = credential };
            await using (RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token))
            {
                Assert.Single(reader.Streams);
                using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(timeout.Token));
                Assert.Equal(new byte[] { 43, 57 }, packet.Data.ToArray());
                await server;
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("Basic realm=\"camera\"", 2)]
        [InlineData("Digest realm=\"camera\", nonce=\"one\"", 2)]
        [InlineData("Digest realm=\"camera\", nonce=\"one\", algorithm=unknown", 1)]
        [InlineData("Digest realm=\"camera\", nonce=\"one\", qop=\"unknown\"", 1)]
        [InlineData("Digest realm=\"camera\"", 1)]
        public async Task OnlyRetriesASupportedChallengeOnce(string challenge, int requests)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Credentials = new NetworkCredential("guest", string.Empty) };
            Task<RtspReader> opening = RtspReader.OpenAsync(address, allocator, options, timeout.Token).AsTask();
            using TcpClient client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using NetworkStream stream = client.GetStream();
            using StreamReader input = new(stream, Encoding.UTF8, leaveOpen: true);
            for (int i = 1; i <= requests; i++)
            {
                string? authorization = await ReadAsync(input, "DESCRIBE", address.AbsoluteUri, i, timeout.Token);
                if (i == 1)
                {
                    Assert.Null(authorization);
                }
                else
                {
                    Assert.NotNull(authorization);
                }
                await RespondAsync(stream, i, "401 Unauthorized", $"WWW-Authenticate: {challenge}\r\n", "", timeout.Token);
            }
            RtspRequestException failure = await Assert.ThrowsAsync<RtspRequestException>(() => opening);
            Assert.Equal(401, failure.StatusCode);
            Assert.Equal("DESCRIBE", failure.Method);
            Assert.Null(await input.ReadLineAsync(timeout.Token));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task ServeAsync(TcpListener listener, Uri address, NetworkCredential credential,
            string algorithm, string? quality, bool userHash, CancellationToken token)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(token);
            await using NetworkStream stream = client.GetStream();
            using StreamReader input = new(stream, Encoding.UTF8, leaveOpen: true);
            string basis = address.AbsoluteUri + "/";
            string media = basis + "track?type=sound&index=0";
            Assert.Null(await ReadAsync(input, "DESCRIBE", address.AbsoluteUri, 1, token));
            string other = algorithm.StartsWith("SHA", StringComparison.Ordinal)
                ? "WWW-Authenticate: Digest realm=\"other\", nonce=\"weak\", algorithm=MD5\r\n" : string.Empty;
            await RespondAsync(stream, 1, "401 Unauthorized",
                "WWW-Authenticate: Basic realm=\"other\"\r\n" + other + Challenge("a", false), "", token);
            string? firstNonce = await VerifyAsync("DESCRIBE", address.AbsoluteUri, 2, "a", 1);
            await RespondAsync(stream, 2, "200 OK", $"Content-Base: {basis}\r\n",
                "v=0\r\ns=Camera\r\na=control:*\r\nm=audio 0 RTP/AVP 0\r\na=control:track?type=sound&index=0\r\n", token);
            Assert.Equal(firstNonce, await VerifyAsync("SETUP", media, 3, "a", 2));
            await RespondAsync(stream, 3, "401 Unauthorized", Challenge("b", true), "", token);
            string? newNonce = await VerifyAsync("SETUP", media, 4, "b", 1);
            if (quality is not null)
            {
                Assert.NotEqual(firstNonce, newNonce);
            }
            await RespondAsync(stream, 4, "200 OK", "Session: media;timeout=1\r\nTransport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n", "", token);
            Assert.Equal(newNonce, await VerifyAsync("PLAY", basis, 5, "b", 2));
            await RespondAsync(stream, 5, "200 OK", "Session: media\r\n", "", token);
            Assert.Equal(newNonce, await VerifyAsync("OPTIONS", basis, 6, "b", 3));
            await RespondAsync(stream, 6, "401 Unauthorized", Challenge("c", true), "", token);
            await VerifyAsync("OPTIONS", basis, 7, "c", 1);
            await RespondAsync(stream, 7, "200 OK", "Session: media\r\n", "", token);
            byte[] packet = RtspTestPeer.Packet(0, 0, false, [43, 57]);
            packet[1] = 0;
            await stream.WriteAsync(new byte[] { (byte)'$', 0, 0, (byte)packet.Length }, token);
            await stream.WriteAsync(packet, token);

            string Challenge(string nonce, bool stale)
            {
                string values = $"realm=\"room, one\", opaque=\"cam,\\\"01\", nonce=\"{nonce}\", algorithm={algorithm}";
                if (quality == "auth") { values += ", qop=\"auth-int, auth\""; }
                if (quality == "auth-int") { values += ", qop=\"auth-int\""; }
                if (userHash) { values += ", userhash=true, charset=UTF-8"; }
                if (stale) { values += ", stale=true"; }
                return $"WWW-Authenticate: Digest {values}\r\n";
            }

            string Hash(string value)
            {
                byte[] data = Encoding.UTF8.GetBytes(value);
                return Convert.ToHexStringLower(algorithm.StartsWith("MD5", StringComparison.Ordinal)
                    ? MD5.HashData(data) : SHA256.HashData(data));
            }

            async Task<string?> VerifyAsync(string method, string target, int sequence, string nonce, int count)
            {
                string field = Assert.IsType<string>(await ReadAsync(input, method, target, sequence, token));
                Assert.StartsWith("Digest ", field, StringComparison.Ordinal);
                Assert.Contains("opaque=\"cam,\\\"01\"", field, StringComparison.Ordinal);
                Assert.Contains($"uri=\"{target}\"", field, StringComparison.Ordinal);
                string username = userHash ? Hash("camera:room, one") : "camera";
                Assert.Contains($"username=\"{username}\"", field, StringComparison.Ordinal);
                string? cnonce = null;
                const string parameter = "cnonce=\"";
                int start = field.IndexOf(parameter, StringComparison.Ordinal);
                if (start > 0)
                {
                    start += parameter.Length;
                    cnonce = field[start..field.IndexOf('"', start)];
                }
                string a1 = Hash($"camera:room, one:{credential.Password}");
                if (algorithm.EndsWith("-sess", StringComparison.Ordinal))
                {
                    a1 = Hash($"{a1}:{nonce}:{cnonce}");
                }
                string entity = quality == "auth-int" ? ":" + Hash(string.Empty) : string.Empty;
                string a2 = Hash($"{method}:{target}{entity}");
                string nc = FormattableString.Invariant($"{count:x8}");
                string response = Hash($"{a1}:{nonce}:{a2}");
                if (quality is not null)
                {
                    Assert.False(string.IsNullOrEmpty(cnonce));
                    Assert.Contains($"qop={quality}", field, StringComparison.Ordinal);
                    Assert.Contains($"nc={nc}", field, StringComparison.Ordinal);
                    response = Hash($"{a1}:{nonce}:{nc}:{cnonce}:{quality}:{a2}");
                }
                Assert.Contains($"response=\"{response}\"", field, StringComparison.Ordinal);
                return cnonce;
            }
        }

        private static async Task<string?> ReadAsync(StreamReader input, string method, string target, int sequence, CancellationToken token)
        {
            Assert.Equal($"{method} {target} RTSP/1.0", await input.ReadLineAsync(token));
            string? authorization = null;
            bool matched = false;
            while (await input.ReadLineAsync(token) is { Length: > 0 } line)
            {
                if (line.StartsWith("Authorization: ", StringComparison.Ordinal))
                {
                    Assert.Null(authorization);
                    authorization = line["Authorization: ".Length..];
                }
                matched |= line == FormattableString.Invariant($"CSeq: {sequence}");
            }
            Assert.True(matched);
            return authorization;
        }

        private static ValueTask RespondAsync(NetworkStream stream, int sequence, string status, string headers, string body,
            CancellationToken token)
        {
            string response = FormattableString.Invariant(
                $"RTSP/1.0 {status}\r\nCSeq: {sequence}\r\n{headers}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
            return stream.WriteAsync(Encoding.UTF8.GetBytes(response), token);
        }
    }
}
