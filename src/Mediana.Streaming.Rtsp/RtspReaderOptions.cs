// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    public class RtspReaderOptions
    {
        public RtspTransport Transport { get; init; } = RtspTransport.InterleavedTcp;
        /// <summary>Send periodic RTCP receiver reports with a per-session random canonical name.</summary>
        public bool SendReceiverReports { get; init; } = true;
        /// <summary>Optional zero-based SDP media index. The reader otherwise opens the supported tracks.</summary>
        public int? TrackIndex { get; init; }
        /// <summary>Maximum time to wait for missing UDP packets after a later packet arrives.</summary>
        public TimeSpan UdpReorderDelay { get; init; } = TimeSpan.FromMilliseconds(40);
        /// <summary>Credentials supplied when the RTSP server challenges the connection.</summary>
        public NetworkCredential? Credentials { get; init; }
        /// <summary>Additional depacketizer factories tried before the built-in RTP mappings.</summary>
        public IReadOnlyList<IRtpDepacketizerFactory> Depacketizers { get; init; } = [];
    }
}
