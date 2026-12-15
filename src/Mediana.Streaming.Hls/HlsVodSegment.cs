// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.MpegTs;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Streaming.Hls
{
    /// <summary>Packet ranges are present for copied tracks only. Duration includes any copied audio tail.
    /// The video window always describes the actual picture interval on the input clock.</summary>
    public record HlsVodSegment(HlsVideoWindow Video, MediaDuration Duration, IndexedPacketRange? VideoPackets,
        IndexedPacketRange? AudioPackets, MpegTsSizeEstimate Size)
    {
        public int Number => Video.Number;
        internal MpegTsSegmentTimeline? Preceding { get; init; }
    }
}
