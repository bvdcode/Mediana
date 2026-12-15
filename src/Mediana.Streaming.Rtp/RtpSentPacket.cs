// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal struct RtpSentPacket
    {
        public long Number;
        public long SentTicks;
        public int Bytes;
        public uint LossWindow;
    }
}
