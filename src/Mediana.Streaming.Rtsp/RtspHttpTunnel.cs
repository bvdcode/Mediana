// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>QuickTime RTSP tunneling. The GET stream carries ordinary interleaved records.
    /// The paired POST carries one Base64 unit per request or report.</summary>
    internal class RtspHttpTunnel(RtspSocket output, MediaBufferAllocator allocator) : IAsyncDisposable
    {
        private const string ContentType = "application/x-rtsp-tunnelled";
        private const int CookieLength = 22;
        private const int PostLength = 32767;

        public static async ValueTask<RtspHttpTunnel> OpenAsync(Uri address, RtspReaderOptions options,
            RtspSocket input, RtspWireReader reader, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            string cookie = RandomNumberGenerator.GetString("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789", CookieLength);
            string host = address.HostNameType == UriHostNameType.IPv6 ? $"[{address.IdnHost}]" : address.IdnHost;
            if (!address.IsDefaultPort)
            {
                host = FormattableString.Invariant($"{host}:{address.Port}");
            }
            string path = address.PathAndQuery;
            string common = $"Host: {host}\r\nx-sessioncookie: {cookie}\r\nPragma: no-cache\r\nCache-Control: no-cache\r\n";
            string get = $"GET {path} HTTP/1.0\r\n{common}Accept: {ContentType}\r\n\r\n";
            await input.Stream.WriteAsync(Encoding.ASCII.GetBytes(get), cancellationToken).ConfigureAwait(false);
            RtspMessage response = await reader.ReadResponseAsync(true, cancellationToken).ConfigureAwait(false);
            ValidateResponse(response);

            RtspSocket output = await RtspSocket.ConnectAsync(address, options, input.RemoteAddress, cancellationToken)
                .ConfigureAwait(false);
            bool transferred = false;
            try
            {
                string post = FormattableString.Invariant(
                    $"POST {path} HTTP/1.0\r\n{common}Content-Type: {ContentType}\r\nContent-Length: {PostLength}\r\n\r\n");
                await output.Stream.WriteAsync(Encoding.ASCII.GetBytes(post), cancellationToken).ConfigureAwait(false);
                transferred = true;
                return new(output, allocator);
            }
            finally
            {
                if (!transferred)
                {
                    await output.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private static void ValidateResponse(RtspMessage response)
        {
            if (response.Status != 200)
            {
                throw new RtspRequestException("HTTP GET", response.Status);
            }
            if (response.Get("Content-Type") is string type &&
                !type.Split(';', 2)[0].Trim().Equals(ContentType, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The HTTP response is not an RTSP tunnel.");
            }
            if (response.Get("Transfer-Encoding") is not null ||
                response.Get("Content-Encoding") is string encoding && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("The RTSP tunnel requires an unencoded HTTP response stream.");
            }
        }

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            int length = Base64.GetMaxEncodedToUtf8Length(data.Length);
            using WritableMediaBuffer buffer = allocator.Allocate(length);
            try
            {
                Base64.EncodeToUtf8(data.Span, buffer.Span, out _, out int written);
                await output.Stream.WriteAsync(buffer.Memory[..written], cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(buffer.Span[..length]);
            }
        }

        public void Abort() => output.Abort();

        public ValueTask DisposeAsync()
        {
            GC.SuppressFinalize(this);
            return output.DisposeAsync();
        }
    }
}
