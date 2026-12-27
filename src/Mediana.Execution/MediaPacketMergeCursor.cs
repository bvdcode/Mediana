// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    internal class MediaPacketMergeCursor(IEncodedPacketSource source)
    {
        private readonly IEncodedPacketSource source = source ?? throw new ArgumentNullException(nameof(source));
        private readonly int streamIndex = source.Stream.StreamIndex;
        private MediaPacket? pending;
        private MediaTimestamp? previous;

        internal bool Ended { get; private set; }

        internal MediaPacket? Pending => pending;

        internal async ValueTask ReadIfNeededAsync(CancellationToken cancellationToken)
        {
            if (pending is not null || Ended)
            {
                return;
            }
            MediaPacket? packet = await source.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet is null)
            {
                Ended = true;
                return;
            }
            if (cancellationToken.IsCancellationRequested)
            {
                packet.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }
            MediaTimestamp? timestamp = packet.DecodeTime;
            if (timestamp is null)
            {
                packet.Dispose();
                throw new NotSupportedException("Packet merging requires known decode times.");
            }
            if (packet.StreamIndex != streamIndex ||
                (previous is MediaTimestamp last && timestamp.Value.CompareTo(last) <= 0))
            {
                packet.Dispose();
                throw new InvalidDataException("An encoding source changed its stream or returned unordered decode times.");
            }
            previous = timestamp;
            pending = packet;
        }

        internal MediaPacket TakePending()
        {
            MediaPacket packet = pending ?? throw new InvalidOperationException("The merge cursor has no pending packet.");
            pending = null;
            return packet;
        }

        internal void Dispose()
        {
            pending?.Dispose();
            pending = null;
        }
    }
}
