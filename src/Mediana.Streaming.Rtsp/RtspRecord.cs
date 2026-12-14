// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtsp
{
    internal readonly record struct RtspRecord(byte Channel, ReadOnlyMemory<byte> Payload, RtspMessage? Response)
    {
        public RtspRecord(RtspMessage response) : this(0, default, response) { }

        public RtspRecord(byte channel, ReadOnlyMemory<byte> payload) : this(channel, payload, null) { }
    }
}
