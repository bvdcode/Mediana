// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal readonly record struct RtpAacAuHeader(
        int Size, long Index, int? CompositionDelta, int DecodeDelta, bool? RandomAccess);
}
