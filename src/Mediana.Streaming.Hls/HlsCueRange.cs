// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>Grow a local index for audio interleaving and decoder history while retaining the original AVC cut.</summary>
    internal class HlsCueRange(int first, int exclusive, int count)
    {
        private int? videoCount;
        private int trailingPackets;
        private int history;
        private int lookahead;

        public int Opening => first - history;
        public int End => exclusive + lookahead;

        public HlsCueSelection Select(ContainerCueWindow packets, HlsVideoWindow window, MediaTimeRange presentation)
        {
            videoCount ??= packets.VideoPacketCount;
            // Resolve lookahead first, with a fixed left boundary. Preroll then keeps the right boundary fixed.
            if (Opening == first) { trailingPackets = packets.VideoPacketCount - videoCount.Value; }
            int offset = packets.VideoPacketCount - trailingPackets - videoCount.Value;
            if (trailingPackets < 0 || offset < 0)
            {
                throw new InvalidDataException("The expanded cue window lost part of the requested video range.");
            }
            return new(packets, window, presentation, exclusive == count,
                checked(packets.FirstVideoPacket + offset), videoCount.Value);
        }

        public bool ExtendEnd()
        {
            if (Opening != first || End == count) { return false; }
            lookahead += Math.Min(count - End, lookahead + 1);
            return true;
        }

        public bool ExtendOpening()
        {
            if (Opening == 0) { return false; }
            history += Math.Min(Opening, history + 1);
            return true;
        }
    }
}
