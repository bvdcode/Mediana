// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Supported values of the H.264 SDP packetization-mode parameter.</summary>
    public enum RtpH264PacketizationMode
    {
        SingleNalUnit = 0,
        NonInterleaved = 1
    }
}
