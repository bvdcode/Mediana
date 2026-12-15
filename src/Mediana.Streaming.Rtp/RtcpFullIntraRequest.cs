// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    /// <summary>One FIR target. Advance the command sequence for a new request and reuse it for repetitions.</summary>
    public readonly record struct RtcpFullIntraRequest(uint SynchronizationSource, byte Sequence);
}
