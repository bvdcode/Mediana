// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    internal class IndexedVideoDecodeGroup(IndexedPacketReader reader, MediaReadBudget budget,
        MediaPacket opening, long startPacket, long endPacket, long encoderGroupIndex, MediaTimeRange interval) : IContainerReader, IDisposable
    {
        private MediaPacket? first = opening;
        private long next = startPacket + 1;

        public ContainerInfo Info => reader.Info;
        public IReadOnlyList<EncodedStreamInfo> Streams => reader.Streams;
        public long FrameCount => endPacket - startPacket;
        public long EncoderGroupIndex => encoderGroupIndex;
        public MediaTimeRange Interval => interval;

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (first is MediaPacket packet)
            {
                first = null;
                return packet;
            }
            budget.CountPacketRead();
            if (next == endPacket)
            {
                return null;
            }
            MediaPacket nextPacket = await reader.ReadPacketAtAsync(next, cancellationToken).ConfigureAwait(false);
            next++;
            return nextPacket;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
            first?.Dispose();
            first = null;
            GC.SuppressFinalize(this);
        }
    }
}
