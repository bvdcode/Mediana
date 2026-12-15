// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>A snapshot of one RTSP track. Sender clock correlation is available after an RTCP sender report.</summary>
    public readonly record struct RtspReceptionInfo(
        RtcpReceptionReport Reception, RtcpSenderReport? Sender, string? CanonicalName, uint TimestampOrigin, int ClockRate)
    {
        /// <summary>Wire statistics for the separate RTX source, when present.</summary>
        public RtcpReceptionReport? Retransmission { get; init; }

        /// <summary>Projects a media timestamp onto the sender's NTP timeline within half an RTP wrap of its report.
        /// Returns false if the sender provided no reference clock.</summary>
        public bool TryGetNtpTimestamp(MediaTimestamp timestamp, out ulong ntpTimestamp)
        {
            if (Sender is not RtcpSenderReport sender || sender.NtpTimestamp == 0)
            {
                ntpTimestamp = 0;
                return false;
            }
            long ticks = timestamp.Rescale(new TimeBase(1, ClockRate), TimestampRounding.NearestEven).Value;
            ntpTimestamp = sender.GetNtpTimestamp(unchecked(TimestampOrigin + (uint)ticks), ClockRate);
            return true;
        }
    }
}
