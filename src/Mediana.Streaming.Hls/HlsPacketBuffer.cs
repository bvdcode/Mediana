// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal class HlsPacketBuffer(EncodedStreamInfo stream, IDisposable? owner = null) : IContainerWriter, IDisposable
    {
        private readonly Queue<MediaPacket> packets = [];
        private MediaTimestamp? lastTimestamp;
        private bool completed;
        private bool disposed;
        public MediaPacket? Next => packets.TryPeek(out MediaPacket? packet) ? packet : null;

        public ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed)
            {
                throw new InvalidOperationException("The HLS encoder output is complete.");
            }
            if (packet.StreamIndex != stream.StreamIndex || packet.DecodeTime is not MediaTimestamp timestamp
                || (lastTimestamp is MediaTimestamp previous && timestamp.CompareTo(previous) <= 0))
            {
                throw new InvalidDataException("HLS variants require known strictly increasing decode times.");
            }
            packets.EnsureCapacity(checked(packets.Count + 1));
            packets.Enqueue(packet.Retain());
            lastTimestamp = timestamp;
            return ValueTask.CompletedTask;
        }

        public MediaPacket Take() => packets.Dequeue();

        public ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            completed = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                MediaResourceCleanup.DisposeAll(owner is null ? packets : packets.Append<IDisposable>(owner));
                packets.Clear();
            }
            GC.SuppressFinalize(this);
        }
    }
}
