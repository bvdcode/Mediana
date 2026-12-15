// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtsp
{
    public enum RtspTransport
    {
        InterleavedTcp,
        UnicastUdp,
        /// <summary>Interleaved RTSP through a paired HTTP or HTTPS connection, selected by the URL scheme.</summary>
        HttpTunnel
    }
}
