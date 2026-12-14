// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Depacketizes single-NAL and non-interleaved H.264 RTP streams.</summary>
    public class RtpH264DepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Video || payload.ClockRate != 90000 ||
                !payload.Encoding.Equals("H264", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string? mode = ReadParameter(payload.FormatParameters, "packetization-mode");
            if (mode is not (null or "0" or "1"))
            {
                return null;
            }
            byte[] configuration = ReadConfiguration(ReadParameter(payload.FormatParameters, "sprop-parameter-sets"));
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, "h264", StreamFormats.AvcAnnexBAccessUnit,
                new TimeBase(1, payload.ClockRate), configuration);
            return new RtpH264Depacketizer(stream, mode == "1", allocator);
        }

        private static byte[] ReadConfiguration(string? parameterSets)
        {
            if (parameterSets is null)
            {
                return [];
            }
            List<byte[]> sequences = [];
            List<byte[]> pictures = [];
            foreach (string item in parameterSets.Split(','))
            {
                byte[] data = new byte[item.Length];
                if (!Convert.TryFromBase64String(item, data, out int size))
                {
                    throw new InvalidDataException("Invalid H.264 RTP parameter-set encoding.");
                }
                Array.Resize(ref data, size);
                switch (H264Nal.Type(data))
                {
                    case 7 when data.Length >= 4:
                        sequences.Add(data);
                        break;
                    case 8:
                        pictures.Add(data);
                        break;
                    default:
                        throw new InvalidDataException("Unexpected H.264 RTP parameter-set type.");
                }
            }
            return H264ConfigurationRecord.Write(4, sequences, pictures);
        }

        private static string? ReadParameter(string? parameters, string name)
        {
            if (parameters is null)
            {
                return null;
            }
            foreach (string parameter in parameters.Split(';', StringSplitOptions.TrimEntries))
            {
                int equals = parameter.IndexOf('=');
                if (equals > 0 && parameter.AsSpan(0, equals).Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return parameter[(equals + 1)..].Trim();
                }
            }
            return null;
        }
    }
}
