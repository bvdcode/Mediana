// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;

namespace Mediana.Streaming.Hls
{
    internal class HlsCopySegmentWriter(MpegTsWriter transport, HlsVodSegment segment) : IContainerWriter
    {
        private long video = segment.VideoPackets!.Value.PacketCount;
        private long audio = segment.AudioPackets?.PacketCount ?? 0;

        public ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            long remaining = packet.StreamIndex switch
            {
                0 => --video,
                1 => --audio,
                _ => throw new InvalidDataException("The segment contains an unplanned track.")
            };
            if (remaining < 0) { throw new InvalidDataException("The segment contains more packets than planned."); }
            return remaining == 0 ? transport.WriteFinalPacketAsync(packet, cancellationToken)
                : transport.WritePacketAsync(packet, cancellationToken);
        }

        public ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            if (video != 0 || audio != 0) { throw new InvalidDataException("The segment ended before its planned packet count."); }
            return transport.CompleteAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
