// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Native-endian PCM16 as delivered by the L16 receiver, in the negotiated RTP channel order.</summary>
    public record RtpL16Format : PcmSampleBlockFormat
    {
        private RtpL16Format(RtpPayloadDescription payload, string? channelOrder, bool hasPreEmphasis)
            : base(payload.ClockRate, payload.Channels, 16, floatingPoint: false, bigEndian: !BitConverter.IsLittleEndian)
        {
            ChannelOrderParameter = channelOrder;
            HasCdPreEmphasis = hasPreEmphasis;
        }

        /// <summary>Normalized RFC 3190 channel-order parameter, or null for the default RTP order.</summary>
        public string? ChannelOrderParameter { get; }

        /// <summary>The source signalled 50/15 microsecond pre-emphasis. The receiver preserves the samples.</summary>
        public bool HasCdPreEmphasis { get; }

        internal static RtpL16Format? FromMapping(RtpPayloadDescription payload)
        {
            // Both RTSP interleaving and UDP require a complete channel group in a single packet.
            const int maximumChannels = (ushort.MaxValue - RtpPacket.FixedHeaderBytes) / sizeof(short);
            if (payload.ClockRate <= 0 || payload.Channels is < 1 or > maximumChannels || payload.PayloadType > 127)
            {
                return null;
            }
            RtpPayloadDescription? assigned = RtpPayloadDescription.GetStaticMapping(payload.PayloadType, payload.Kind);
            if (assigned is not null && (assigned.Encoding != "L16" || assigned.ClockRate != payload.ClockRate ||
                assigned.Channels != payload.Channels))
            {
                return null;
            }

            RtpFormatParameters parameters = new(payload.FormatParameters);
            string? emphasis = parameters.Get("emphasis");
            if (emphasis is not (null or "50-15"))
            {
                return null;
            }
            string? order = parameters.Get("channel-order")?.ToUpperInvariant();
            RtpL16Format result = new(payload, order, emphasis is not null);
            if (order is not null && result.GetChannelOrder()?.Length != payload.Channels)
            {
                return null;
            }
            return result;
        }

        internal int GetSampleCount(ReadOnlySpan<byte> payload)
        {
            if (payload.Length % BlockAlignment != 0)
            {
                throw new InvalidDataException("The L16 packet ends in an incomplete channel group.");
            }
            return payload.Length / BlockAlignment;
        }

        internal override string[]? GetChannelOrder() => ChannelOrderParameter switch
        {
            null => ChannelCount switch
            {
                3 => ["front-left", "front-right", "front-center"],
                4 => ["front-left", "front-center", "front-right", "back-center"],
                5 => ["front-left", "front-right", "front-center", "side-left", "side-right"],
                6 => ["front-left", "front-left-of-center", "front-center", "front-right", "front-right-of-center", "back-center"],
                _ => base.GetChannelOrder()
            },
            "DV.LRLSRS" => ["front-left", "front-right", "side-left", "side-right"],
            "DV.LRCS" => ["front-left", "front-right", "front-center", "back-center"],
            "DV.LRCWO" => ["front-left", "front-right", "front-center", "low-frequency"],
            "DV.LRLSRSC" => ["front-left", "front-right", "side-left", "side-right", "front-center"],
            "DV.LRLSRSCS" => ["front-left", "front-right", "side-left", "side-right", "front-center", "back-center"],
            "DV.LMIXRMIXTWOQ1Q2" => ["mix-left", "mix-right", "T", "low-frequency", "Q1", "Q2"],
            "DV.LRCWOLSRSLMIXRMIX" => ["front-left", "front-right", "front-center", "low-frequency",
                "side-left", "side-right", "mix-left", "mix-right"],
            "DV.LRCWOLS1RS1LS2RS2" => ["front-left", "front-right", "front-center", "low-frequency",
                "surround-left-1", "surround-right-1", "surround-left-2", "surround-right-2"],
            "DV.LRCWOLSRSLCRC" => ["front-left", "front-right", "front-center", "low-frequency",
                "side-left", "side-right", "front-left-of-center", "front-right-of-center"],
            _ => null
        };
    }
}
