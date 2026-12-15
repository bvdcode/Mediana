// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Enables negotiated transport-wide feedback over unicast UDP. The history is per transport.
    /// The interval applies to periodic feedback. The -02 extension sends reports only on request.</summary>
    public class RtspTransportFeedbackOptions
    {
        public int HistoryPackets { get; }
        public TimeSpan Interval { get; }

        public RtspTransportFeedbackOptions(int historyPackets, TimeSpan interval)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(historyPackets, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(historyPackets, Rtp.RtpTransportRecorder.MaxHistoryPackets);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(interval, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
            HistoryPackets = historyPackets;
            Interval = interval;
        }
    }
}
