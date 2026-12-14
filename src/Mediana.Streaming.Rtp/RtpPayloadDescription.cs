// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Streaming.Rtp
{
    /// <summary>An RTP payload mapping negotiated outside the transport, for example in SDP.</summary>
    public record RtpPayloadDescription(
        byte PayloadType, MediaKind Kind, string Encoding, int ClockRate, int Channels, string? FormatParameters = null)
    {
        /// <summary>Optional picture size declared by signaling outside RTP.</summary>
        public int? Width { get; init; }
        public int? Height { get; init; }
    }
}
