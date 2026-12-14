// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Receives VP9/90000 (RFC 9628), retaining the base spatial layer and all its temporal layers.</summary>
    public class RtpVp9DepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("VP9", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            RtpFormatParameters parameters = new(payload.FormatParameters);
            if (parameters.ReadNonnegative("profile-id") > 3)
            {
                return null;
            }
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, "vp9", StreamFormats.Vp9, new(1, payload.ClockRate));
            return new RtpVp9Depacketizer(stream, allocator);
        }
    }
}
