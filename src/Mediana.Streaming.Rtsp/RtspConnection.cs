// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspConnection : IAsyncDisposable
    {
        private readonly TcpClient client;
        private readonly Stream stream;
        private readonly RtspWireReader reader;
        private readonly NetworkCredential? credential;
        private int sequence;
        private string? authorization;

        private RtspConnection(TcpClient client, Stream stream, MediaBufferAllocator allocator, NetworkCredential? credential)
        {
            this.client = client;
            this.credential = credential;
            this.stream = stream;
            reader = new(stream, allocator);
        }

        public static async ValueTask<RtspConnection> ConnectAsync(Uri address, MediaBufferAllocator allocator,
            RtspReaderOptions options, CancellationToken cancellationToken)
        {
            SslClientAuthenticationOptions? tls = RtspTls.CreateOptions(address, options);
            TcpClient client = new();
            Stream? stream = null;
            bool transferred = false;
            try
            {
                await client.ConnectAsync(address.IdnHost, GetPort(address), cancellationToken).ConfigureAwait(false);
                stream = client.GetStream();
                if (tls is not null)
                {
                    SslStream secure = new(stream);
                    stream = secure;
                    await secure.AuthenticateAsClientAsync(tls, cancellationToken).ConfigureAwait(false);
                }
                RtspConnection connection = new(client, stream, allocator, options.Credentials);
                transferred = true;
                return connection;
            }
            finally
            {
                if (!transferred)
                {
                    await CloseAsync(client, stream).ConfigureAwait(false);
                }
            }
        }

        public IPAddress LocalAddress => NormalizeAddress(((IPEndPoint)client.Client.LocalEndPoint!).Address);
        public IPAddress RemoteAddress => NormalizeAddress(((IPEndPoint)client.Client.RemoteEndPoint!).Address);

        internal static IPAddress NormalizeAddress(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        public static int GetPort(Uri address) => !address.IsDefaultPort ? address.Port : address.Scheme switch
        {
            "rtsp" => 554,
            "rtsps" => 322,
            _ => throw new ArgumentException("Unknown RTSP scheme.", nameof(address))
        };

        public async ValueTask<RtspMessage> ExchangeAsync(string method, Uri address, string headers, CancellationToken cancellationToken)
        {
            RtspMessage response = await ExchangeCoreAsync(method, address, headers, cancellationToken).ConfigureAwait(false);
            if (response.Status == 401 && authorization is null && credential is not null &&
                response.Get("WWW-Authenticate") is string challenge &&
                challenge.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            {
                authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credential.UserName}:{credential.Password}"));
                response = await ExchangeCoreAsync(method, address, headers, cancellationToken).ConfigureAwait(false);
            }
            EnsureSuccess(response, method);
            return response;
        }

        private async ValueTask<RtspMessage> ExchangeCoreAsync(string method, Uri address, string headers, CancellationToken cancellationToken)
        {
            int cseq = await SendAsync(method, address, headers, cancellationToken).ConfigureAwait(false);
            RtspRecord record = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new EndOfStreamException("The RTSP server closed before replying.");
            if (record.Response is not RtspMessage response || ReadSequence(response) != cseq)
            {
                throw new InvalidDataException("The RTSP reply does not match the outstanding request.");
            }
            return response;
        }

        public async ValueTask<int> SendAsync(string method, Uri address, string headers, CancellationToken cancellationToken)
        {
            int cseq = Interlocked.Increment(ref sequence);
            string authentication = authorization is null ? string.Empty : $"Authorization: {authorization}\r\n";
            string request = FormattableString.Invariant($"{method} {address.AbsoluteUri} RTSP/1.0\r\nCSeq: {cseq}\r\n{authentication}{headers}\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), cancellationToken).ConfigureAwait(false);
            return cseq;
        }

        public ValueTask SendInterleavedAsync(byte channel, Memory<byte> record, CancellationToken cancellationToken)
        {
            record.Span[0] = (byte)'$';
            record.Span[1] = channel;
            BinaryPrimitives.WriteUInt16BigEndian(record.Span[2..], checked((ushort)(record.Length - 4)));
            return stream.WriteAsync(record, cancellationToken);
        }

        public static int ReadSequence(RtspMessage response) =>
            int.TryParse(response.Get("CSeq"), NumberStyles.None, CultureInfo.InvariantCulture, out int cseq)
                ? cseq : throw new InvalidDataException("The RTSP response has no valid CSeq.");

        public static void EnsureSuccess(RtspMessage response, string method)
        {
            if (response.Status is < 200 or >= 300)
            {
                throw new RtspRequestException(method, response.Status);
            }
        }

        public ValueTask<RtspRecord?> ReadAsync(CancellationToken cancellationToken) => reader.ReadAsync(cancellationToken);

        public void Abort() => client.Dispose();

        private static async ValueTask CloseAsync(TcpClient client, Stream? stream)
        {
            try
            {
                if (stream is not null)
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                client.Dispose();
            }
        }

        public ValueTask DisposeAsync()
        {
            reader.Dispose();
            GC.SuppressFinalize(this);
            return CloseAsync(client, stream);
        }
    }
}
