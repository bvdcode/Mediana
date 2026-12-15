// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Sender counters and matching samples of the NTP (32.32) and RTP clocks.</summary>
    public readonly record struct RtcpSenderReport(
        uint SynchronizationSource, ulong NtpTimestamp, uint RtpTimestamp, uint PacketCount, uint OctetCount)
    {
        /// <summary>Maps an RTP timestamp within half an RTP wrap of this report to the sender's NTP clock.</summary>
        public ulong GetNtpTimestamp(uint timestamp, int clockRate)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(clockRate);
            if (NtpTimestamp == 0)
            {
                throw new InvalidOperationException("The sender did not provide a reference clock.");
            }
            long difference = unchecked((int)(timestamp - RtpTimestamp));
            long offset = (difference << 32) / clockRate;
            return unchecked(NtpTimestamp + (ulong)offset);
        }
    }
}
