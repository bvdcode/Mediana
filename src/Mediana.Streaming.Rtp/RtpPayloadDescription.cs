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

        /// <summary>Returns a supported static RTP/AVP assignment when no explicit mapping was signalled.</summary>
        public static RtpPayloadDescription? GetStaticMapping(byte payloadType, MediaKind mediaKind) => (mediaKind, payloadType) switch
        {
            (MediaKind.Audio, 0) => new(payloadType, mediaKind, "PCMU", 8000, 1),
            (MediaKind.Audio, 8) => new(payloadType, mediaKind, "PCMA", 8000, 1),
            (MediaKind.Audio, 9) => new(payloadType, mediaKind, "G722", 8000, 1),
            (MediaKind.Audio, 10) => new(payloadType, mediaKind, "L16", 44100, 2),
            (MediaKind.Audio, 11) => new(payloadType, mediaKind, "L16", 44100, 1),
            (MediaKind.Audio, 18) => new(payloadType, mediaKind, "G729", 8000, 1),
            (MediaKind.Video, 26) => new(payloadType, mediaKind, "JPEG", 90000, 1),
            _ => null
        };
    }
}
