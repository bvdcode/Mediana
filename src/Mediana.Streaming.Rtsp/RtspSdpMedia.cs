// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspSdpMedia(int index, MediaKind? kind, string transport, byte[] payloadTypes)
    {
        private readonly Dictionary<byte, RtpPayloadDescription> mappings = [];
        private readonly Dictionary<byte, string> parameters = [];
        private readonly Dictionary<byte, (int Width, int Height)> frameSizes = [];
        private readonly RtspSdpFeedback feedback = new();
        private readonly Dictionary<uint, uint> repairSources = [];
        private (int Width, int Height)? dimensions;

        public string Profile { get; } = transport;
        public string? MikeyOffer { get; private set; }

        public int Index { get; } = index;
        public string? Control { get; set; }

        public static RtspSdpMedia Parse(int index, string line)
        {
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
            {
                throw new InvalidDataException("The SDP media description is incomplete.");
            }
            MediaKind? kind = parts[0] switch
            {
                "audio" => MediaKind.Audio,
                "video" => MediaKind.Video,
                _ => null
            };
            List<byte> types = [];
            if (kind is not null && (parts[2].Equals("RTP/AVP", StringComparison.OrdinalIgnoreCase) ||
                parts[2].Equals("RTP/SAVP", StringComparison.OrdinalIgnoreCase) ||
                parts[2].Equals("RTP/AVPF", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string part in parts[3..])
                {
                    if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out byte type) || type > 127)
                    {
                        throw new InvalidDataException("Invalid SDP RTP payload type.");
                    }
                    types.Add(type);
                }
            }
            return new(index, kind, parts[2], types.ToArray());
        }

        public void ReadAttribute(string line)
        {
            if (kind is not MediaKind mediaKind || payloadTypes.Length == 0)
            {
                return;
            }
            if (line.StartsWith("key-mgmt:", StringComparison.Ordinal))
            {
                const string prefix = "key-mgmt:mikey ";
                if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || MikeyOffer is not null ||
                    !Profile.Equals("RTP/SAVP", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException("Unsupported RTSP track key management.");
                }
                MikeyOffer = line[prefix.Length..].Trim();
            }
            else if (line.StartsWith("rtcp-fb:", StringComparison.Ordinal))
            {
                feedback.ReadCapability(line[8..]);
            }
            else if (line.StartsWith("extmap:", StringComparison.Ordinal))
            {
                feedback.ReadExtension(line[7..]);
            }
            else if (line.StartsWith("ssrc-group:", StringComparison.Ordinal))
            {
                string[] parts = line[11..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3 && parts[0].Equals("FID", StringComparison.OrdinalIgnoreCase) &&
                    uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint source) &&
                    uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out uint repair))
                {
                    if (source == repair || !repairSources.TryAdd(source, repair))
                    {
                        throw new InvalidDataException("Invalid or repeated SDP retransmission source association.");
                    }
                }
            }
            else if (line.StartsWith("fmtp:", StringComparison.Ordinal))
            {
                (byte pt, string value) = SplitAttribute(line[5..]);
                parameters[pt] = value;
            }
            else if (mediaKind == MediaKind.Video && line.StartsWith("framesize:", StringComparison.Ordinal))
            {
                (byte pt, string value) = SplitAttribute(line[10..]);
                frameSizes[pt] = ReadDimensions(value, '-');
            }
            else if (mediaKind == MediaKind.Video && line.StartsWith("x-dimensions:", StringComparison.Ordinal))
            {
                dimensions = ReadDimensions(line.AsSpan(13), ',');
            }
            else if (line.StartsWith("rtpmap:", StringComparison.Ordinal))
            {
                (byte pt, string value) = SplitAttribute(line[7..]);
                string[] parts = value.Split('/');
                if (parts.Length is < 2 or > 3 || parts[0].Length == 0 ||
                    !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int clockRate) || clockRate == 0)
                {
                    throw new InvalidDataException("Invalid SDP RTP payload mapping.");
                }
                int channels = 1;
                if (parts.Length == 3 &&
                    (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out channels) || channels == 0))
                {
                    throw new InvalidDataException("Invalid SDP RTP channel count.");
                }
                mappings[pt] = new(pt, mediaKind, parts[0], clockRate, channels);
            }
        }

        private bool UsesFeedback(RtspReaderOptions options) =>
            options.Transport == RtspTransport.UnicastUdp && options.SendReceiverReports &&
            Profile.Equals("RTP/AVPF", StringComparison.OrdinalIgnoreCase);

        public RtspTransportFeedback? CreateTransportFeedback(byte payload, RtspReaderOptions options, MediaBufferAllocator allocator) =>
            UsesFeedback(options) ? feedback.Create(payload, options.TransportFeedback, allocator) : null;

        public RtspUdpFeedback? CreateFeedback(RtpPayloadDescription media, RtspReaderOptions options)
        {
            if (!UsesFeedback(options) || !feedback.AllowsNack(media.PayloadType) || options.UdpReorderDelay == TimeSpan.Zero)
            {
                return null;
            }
            TimeSpan holdoff = options.UdpNackDelay ?? options.UdpReorderDelay / 4;
            if (holdoff >= options.UdpReorderDelay)
            {
                return null;
            }
            foreach (RtpPayloadDescription candidate in GetMappings())
            {
                if (RtpRetransmissionFormat.TryMatch(media, candidate, out RtpRetransmissionFormat mapping))
                {
                    return new(options.UdpReorderDelay, holdoff, mapping, repairSources);
                }
            }
            return new(options.UdpReorderDelay, holdoff, null, repairSources);
        }

        public IEnumerable<RtpPayloadDescription> GetMappings()
        {
            if (kind is not MediaKind mediaKind)
            {
                yield break;
            }
            foreach (byte pt in payloadTypes)
            {
                if (!mappings.TryGetValue(pt, out RtpPayloadDescription? map))
                {
                    map = RtpPayloadDescription.GetStaticMapping(pt, mediaKind);
                }
                if (map is not null)
                {
                    (int Width, int Height)? size = frameSizes.TryGetValue(pt, out (int, int) specific) ? specific : dimensions;
                    yield return map with { FormatParameters = parameters.GetValueOrDefault(pt), Width = size?.Width, Height = size?.Height };
                }
            }
        }

        private static (int Width, int Height) ReadDimensions(ReadOnlySpan<char> value, char separator)
        {
            int split = value.IndexOf(separator);
            if (split <= 0 || !int.TryParse(value[..split].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int width) ||
                !int.TryParse(value[(split + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int height) ||
                width == 0 || height == 0)
            {
                throw new InvalidDataException("The SDP picture size is invalid.");
            }
            return (width, height);
        }

        private static (byte PayloadType, string Value) SplitAttribute(string value)
        {
            int space = value.AsSpan().IndexOfAny(' ', '\t');
            if (space < 1 || !byte.TryParse(value.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out byte pt)
                || pt > 127)
            {
                throw new InvalidDataException("Invalid SDP payload attribute.");
            }
            return (pt, value[space..].Trim());
        }
    }
}
