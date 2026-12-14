// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    internal readonly record struct RtpBufferedPacket(RtpPacket Packet, MediaBuffer Buffer, long Arrival);
}
