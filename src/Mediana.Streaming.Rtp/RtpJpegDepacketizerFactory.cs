// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Core.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Reassembles progressive RFC 2435 JPEG pictures as independently decodable Motion JPEG packets.</summary>
    public class RtpJpegDepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("JPEG", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg,
                new TimeBase(1, payload.ClockRate), aspectRatioDescription:
                new VideoAspectRatioDescription(SampleAspectRatio.Square, isDefault: true));
            return new RtpJpegDepacketizer(stream, payload.Width, payload.Height, allocator);
        }
    }
}
