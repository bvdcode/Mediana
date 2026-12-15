// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal struct RtpHistoryEntry
    {
        public byte[]? Packet;
        public long Sent;
        public long LastResend;
        public int Length;
    }
}
