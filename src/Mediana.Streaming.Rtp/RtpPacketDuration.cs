// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal delegate int RtpPacketDuration(ReadOnlySpan<byte> payload);
}
