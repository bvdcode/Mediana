// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtp
{
    public interface IRtpDepacketizerFactory
    {
        /// <summary>Creates a depacketizer or returns null for an unsupported mapping.</summary>
        IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator);
    }
}
