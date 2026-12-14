// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Reassembles VP8 RTP payloads into complete coded frames as specified in RFC 7741.</summary>
    public class RtpVp8DepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("VP8", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, "vp8", StreamFormats.Vp8,
                new TimeBase(1, payload.ClockRate));
            return new RtpVp8Depacketizer(stream, allocator);
        }
    }
}
