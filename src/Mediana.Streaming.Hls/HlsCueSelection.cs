// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal record HlsCueSelection(ContainerCueWindow Packets, HlsVideoWindow Window, MediaTimeRange Presentation,
        bool Last, int VideoPacketCount)
    {
        // Extending the audio history keeps the video cut anchored at the same exclusive cue.
        public int FirstVideoPacket => checked(Packets.FirstVideoPacket + Packets.VideoPacketCount - VideoPacketCount);
    }
}
