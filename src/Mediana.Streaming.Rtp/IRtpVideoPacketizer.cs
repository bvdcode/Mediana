// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>Consumes one coded video access unit and writes successive RTP payloads.</summary>
    public interface IRtpVideoPacketizer
    {
        /// <summary>Returns false after exhaustion. The codec determines the marker for each payload.</summary>
        bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker);
    }
}
