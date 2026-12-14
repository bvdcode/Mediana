// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Extracts AAC access units from MPEG-4 Generic and LATM RTP audio.</summary>
    public class RtpAacDepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Audio || payload.ClockRate <= 0)
            {
                return null;
            }
            if (payload.Encoding.Equals("MPEG4-GENERIC", StringComparison.OrdinalIgnoreCase))
            {
                RtpFormatParameters parameters = new(payload.FormatParameters);
                RtpAacFormat? format = RtpAacFormat.Read(parameters);
                if (format is null)
                {
                    return null;
                }
                byte[] raw = parameters.ReadHex("config");
                AacConfiguration? configuration = AacConfiguration.ReadAudioSpecificConfig(raw, out _);
                return configuration is null ? null : new RtpAacDepacketizer(
                    CreateInfo(payload, streamIndex, raw), configuration, format, allocator);
            }
            return payload.Encoding.Equals("MP4A-LATM", StringComparison.OrdinalIgnoreCase)
                ? CreateLatm(payload, streamIndex, allocator) : null;
        }

        private static IRtpDepacketizer? CreateLatm(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            RtpFormatParameters parameters = new(payload.FormatParameters);
            string? cpresent = parameters.Get("cpresent");
            if (cpresent is not (null or "0" or "1"))
            {
                throw new InvalidDataException("The LATM RTP cpresent value must be 0 or 1.");
            }
            if (cpresent != "0" && parameters.Get("config") is null)
            {
                return null;
            }
            byte[] raw = parameters.ReadHex("config");
            RtpBitReader bits = new(raw, checked(raw.Length * 8));
            RtpLatmConfiguration? latm = RtpLatmConfiguration.Read(raw, ref bits);
            if (latm is null)
            {
                return null;
            }
            if (bits.Remaining >= 8 || bits.Read(bits.Remaining) != 0)
            {
                throw new InvalidDataException("The LATM stream configuration has unexpected trailing data.");
            }
            AacConfiguration? configuration = AacConfiguration.ReadAudioSpecificConfig(latm.AudioSpecificConfig, out _);
            return configuration is null ? null : new RtpLatmDepacketizer(
                CreateInfo(payload, streamIndex, latm.AudioSpecificConfig), configuration, latm, cpresent != "0", allocator);
        }

        private static EncodedStreamInfo CreateInfo(RtpPayloadDescription payload, int streamIndex, byte[] config) =>
            new(streamIndex, MediaKind.Audio, AacConfiguration.CodecId, StreamFormats.Aac, new TimeBase(1, payload.ClockRate), config);
    }
}
