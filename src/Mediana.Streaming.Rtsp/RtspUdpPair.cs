// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspUdpPair(Socket media, Socket control) : IDisposable
    {
        public Socket Media { get; } = media;
        public Socket Control { get; } = control;
        public int MediaPort => ((IPEndPoint)Media.LocalEndPoint!).Port;
        public int ControlPort => ((IPEndPoint)Control.LocalEndPoint!).Port;

        public static RtspUdpPair Bind(IPAddress address, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Socket media = new(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                Socket? control = null;
                bool transferred = false;
                try
                {
                    media.Bind(new IPEndPoint(address, 0));
                    int port = ((IPEndPoint)media.LocalEndPoint!).Port;
                    if ((port & 1) != 0)
                    {
                        continue;
                    }
                    control = new(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                    if (!TryBindControl(control, address, port + 1))
                    {
                        continue;
                    }
                    transferred = true;
                    return new(media, control);
                }
                finally
                {
                    if (!transferred)
                    {
                        media.Dispose();
                        control?.Dispose();
                    }
                }
            }
        }

        private static bool TryBindControl(Socket socket, IPAddress address, int port)
        {
            try
            {
                socket.Bind(new IPEndPoint(address, port));
                return true;
            }
            catch (SocketException exception) when (exception.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                return false;
            }
        }

        public async ValueTask ConnectAsync(IPAddress address, int mediaPort, int controlPort, CancellationToken cancellationToken)
        {
            await Media.ConnectAsync(new IPEndPoint(address, mediaPort), cancellationToken).ConfigureAwait(false);
            await Control.ConnectAsync(new IPEndPoint(address, controlPort), cancellationToken).ConfigureAwait(false);
        }

        public void Dispose()
        {
            Media.Dispose();
            Control.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
