// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    public class RtspReaderOptions
    {
        public RtspTransport Transport { get; init; } = RtspTransport.InterleavedTcp;

        internal bool Interleaved => Transport switch
        {
            RtspTransport.InterleavedTcp or RtspTransport.HttpTunnel => true,
            RtspTransport.UnicastUdp => false,
            _ => throw new ArgumentOutOfRangeException(nameof(Transport))
        };

        /// <summary>Send periodic receiver reports and negotiated UDP feedback with a per-session random canonical name.</summary>
        public bool SendReceiverReports { get; init; } = true;
        /// <summary>Optional arrival feedback when the selected AVPF track advertises transport-cc and its RTP extension.</summary>
        public RtspTransportFeedbackOptions? TransportFeedback { get; init; }
        /// <summary>Optional zero-based SDP media index. The reader otherwise opens the supported tracks.</summary>
        public int? TrackIndex { get; init; }
        /// <summary>Maximum time to wait for missing UDP packets after a later packet arrives.</summary>
        public TimeSpan UdpReorderDelay { get; init; } = TimeSpan.FromMilliseconds(40);
        /// <summary>Wait for reordering before requesting a missing UDP packet on AVPF tracks.
        /// Defaults to one quarter of UdpReorderDelay. A delay at least as long as the reorder window disables NACK.</summary>
        public TimeSpan? UdpNackDelay { get; init; }
        /// <summary>Credentials supplied when the RTSP server challenges the connection.</summary>
        public NetworkCredential? Credentials { get; init; }
        /// <summary>Optional SHA-256 fingerprint of the exact server certificate trusted for RTSPS, in hex.
        /// A pin replaces system chain and host validation. Without a pin the platform validates the server.</summary>
        public string? ServerCertificateSha256 { get; init; }
        /// <summary>Additional depacketizer factories tried before the built-in RTP mappings.</summary>
        public IReadOnlyList<IRtpDepacketizerFactory> Depacketizers { get; init; } = [];
    }
}
