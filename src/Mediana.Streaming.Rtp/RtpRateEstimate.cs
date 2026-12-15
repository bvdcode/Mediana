// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>One interval of transport feedback. Rates include all bytes reported by the sender.
    /// Queue growth is a change in transit time, independent of the clock offset between peers.</summary>
    public readonly record struct RtpRateEstimate(int TargetBitRate, int? DeliveryBitRate,
        TimeSpan? QueueGrowth, long ReceivedPackets, long LostPackets)
    {
        public double LossFraction => LostPackets == 0 ? 0 : (double)LostPackets / (ReceivedPackets + LostPackets);
    }
}
