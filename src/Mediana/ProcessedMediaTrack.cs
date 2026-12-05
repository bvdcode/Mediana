// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    internal class ProcessedMediaTrack(IEncodedPacketSource source, Func<MediaTrackResult> describe, MediaInputProgress? inputProgress = null) : IEncodedPacketSource
    {
        private long packets;
        private long bytes;
        public EncodedStreamInfo Stream => source.Stream;
        internal bool HasCompleteEncodedAudio { get; init; }
        public MediaTrackResult Result => describe() with { Packets = packets, PayloadBytes = bytes };
        internal MediaOperationProgress GetProgress(bool complete)
        {
            (long frames, MediaDuration? duration) = inputProgress?.GetSnapshot() ?? default;
            return new(frames, packets, bytes, duration, complete);
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            MediaPacket? packet = await source.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet is not null)
            {
                packets = checked(packets + 1);
                bytes = checked(bytes + packet.Data.Length);
            }
            return packet;
        }

        public ValueTask DisposeAsync() => source.DisposeAsync();
    }
}
