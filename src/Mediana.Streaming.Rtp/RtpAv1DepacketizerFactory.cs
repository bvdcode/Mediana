// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Restores sized low-overhead AV1 temporal units with in-band sequence configuration.</summary>
    public class RtpAv1DepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("AV1", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            RtpFormatParameters parameters = new(payload.FormatParameters);
            if (parameters.ReadNonnegative("profile") > 2 || parameters.ReadNonnegative("tier") > 1 ||
                parameters.ReadNonnegative("level-idx") > 31)
            {
                return null;
            }
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, Av1CodecConfigurationRecord.CodecId,
                StreamFormats.Av1InBand, new(1, payload.ClockRate));
            return new RtpAv1Depacketizer(stream, allocator);
        }
    }
}
