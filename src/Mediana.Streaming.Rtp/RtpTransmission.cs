// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>One successful send with the transport sequence number and the local monotonic send time.</summary>
    public readonly record struct RtpTransmission(ushort Sequence, int Bytes, TimeSpan SentAt)
    {
        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegative(SentAt.Ticks, nameof(SentAt));
            ArgumentOutOfRangeException.ThrowIfLessThan(Bytes, RtpPacket.FixedHeaderBytes);
        }
    }
}
