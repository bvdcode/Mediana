// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Security;
using System.Net.Sockets;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspSocket : IAsyncDisposable
    {
        private readonly TcpClient client = new();

        private RtspSocket() { }

        public Stream Stream { get; private set; } = Stream.Null;
        public IPAddress LocalAddress => NormalizeAddress(((IPEndPoint)client.Client.LocalEndPoint!).Address);
        public IPAddress RemoteAddress => NormalizeAddress(((IPEndPoint)client.Client.RemoteEndPoint!).Address);

        public static IPAddress NormalizeAddress(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        public static int GetPort(Uri address, RtspTransport transport)
        {
            if (!address.IsDefaultPort)
            {
                return address.Port;
            }
            return (address.Scheme, transport) switch
            {
                ("rtsp", RtspTransport.InterleavedTcp or RtspTransport.UnicastUdp) => 554,
                ("rtsps", RtspTransport.InterleavedTcp) => 322,
                ("rtsp", RtspTransport.HttpTunnel) => 80,
                ("rtsps", RtspTransport.HttpTunnel) => 443,
                _ => throw new ArgumentException("Unknown RTSP scheme or transport.", nameof(address))
            };
        }

        public static async ValueTask<RtspSocket> ConnectAsync(Uri address, RtspReaderOptions options, IPAddress? peer,
            CancellationToken cancellationToken)
        {
            SslClientAuthenticationOptions? tls = RtspTls.CreateOptions(address, options);
            int port = GetPort(address, options.Transport);
            RtspSocket socket = new();
            bool connected = false;
            try
            {
                if (peer is null)
                {
                    await socket.client.ConnectAsync(address.IdnHost, port, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await socket.client.ConnectAsync(peer, port, cancellationToken).ConfigureAwait(false);
                }
                socket.client.NoDelay = true;
                socket.Stream = socket.client.GetStream();
                if (tls is not null)
                {
                    SslStream secure = new(socket.Stream);
                    socket.Stream = secure;
                    await secure.AuthenticateAsClientAsync(tls, cancellationToken).ConfigureAwait(false);
                }
                connected = true;
                return socket;
            }
            finally
            {
                if (!connected)
                {
                    await socket.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        public void Abort() => client.Dispose();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Stream.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                client.Dispose();
                GC.SuppressFinalize(this);
            }
        }
    }
}
