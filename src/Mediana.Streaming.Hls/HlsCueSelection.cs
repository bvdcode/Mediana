// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal record HlsCueSelection(ContainerCueWindow Packets, HlsVideoWindow Window, MediaTimeRange Presentation,
        bool Last, int FirstVideoPacket, int VideoPacketCount);
}
