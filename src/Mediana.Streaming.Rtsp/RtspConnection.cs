// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspConnection : IAsyncDisposable
    {
        private readonly RtspSocket input;
        private readonly RtspWireReader reader;
        private readonly RtspAuthentication? authentication;
        private RtspHttpTunnel? tunnel;
        private int sequence;

        private RtspConnection(RtspSocket input, MediaBufferAllocator allocator, NetworkCredential? credential)
        {
            this.input = input;
            authentication = credential is null ? null : new(credential);
            reader = new(input.Stream, allocator);
        }

        public IPAddress LocalAddress => input.LocalAddress;
        public IPAddress RemoteAddress => input.RemoteAddress;

        public static async ValueTask<RtspConnection> ConnectAsync(Uri address, MediaBufferAllocator allocator,
            RtspReaderOptions options, CancellationToken cancellationToken)
        {
            RtspSocket input = await RtspSocket.ConnectAsync(address, options, null, cancellationToken).ConfigureAwait(false);
            RtspConnection? connection = null;
            bool transferred = false;
            try
            {
                connection = new(input, allocator, options.Credentials);
                if (options.Transport == RtspTransport.HttpTunnel)
                {
                    connection.tunnel = await RtspHttpTunnel.OpenAsync(address, options, input, connection.reader, allocator,
                        cancellationToken).ConfigureAwait(false);
                }
                transferred = true;
                return connection;
            }
            finally
            {
                if (!transferred)
                {
                    connection?.reader.Dispose();
                    await input.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        public async ValueTask<RtspMessage> ExchangeAsync(string method, Uri address, string headers, CancellationToken cancellationToken)
        {
            RtspMessage response = await ExchangeCoreAsync(method, address, headers, cancellationToken).ConfigureAwait(false);
            if (TryAuthenticate(response))
            {
                response = await ExchangeCoreAsync(method, address, headers, cancellationToken).ConfigureAwait(false);
            }
            EnsureSuccess(response, method);
            return response;
        }

        internal bool TryAuthenticate(RtspMessage response) =>
            response.Status == 401 && response.Get("WWW-Authenticate") is string challenge &&
            authentication?.Challenge(challenge) == true;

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
            string? authorization = authentication?.Authorize(method, address);
            string authHeader = authorization is null ? string.Empty : $"Authorization: {authorization}\r\n";
            string request = FormattableString.Invariant($"{method} {address.AbsoluteUri} RTSP/1.0\r\nCSeq: {cseq}\r\n{authHeader}{headers}\r\n");
            await WriteAsync(Encoding.UTF8.GetBytes(request), cancellationToken).ConfigureAwait(false);
            return cseq;
        }

        public ValueTask SendInterleavedAsync(byte channel, Memory<byte> record, CancellationToken cancellationToken)
        {
            record.Span[0] = (byte)'$';
            record.Span[1] = channel;
            BinaryPrimitives.WriteUInt16BigEndian(record.Span[2..], checked((ushort)(record.Length - 4)));
            return WriteAsync(record, cancellationToken);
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

        private ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
            tunnel is null ? input.Stream.WriteAsync(data, cancellationToken) : tunnel.WriteAsync(data, cancellationToken);

        public void Abort()
        {
            input.Abort();
            tunnel?.Abort();
        }

        public async ValueTask DisposeAsync()
        {
            reader.Dispose();
            try
            {
                if (tunnel is not null)
                {
                    await tunnel.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                await input.DisposeAsync().ConfigureAwait(false);
                GC.SuppressFinalize(this);
            }
        }
    }
}
