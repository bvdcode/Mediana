// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaWriter : IContainerWriter
    {
        private readonly Dictionary<int, MatroskaMuxTrack> tracks;
        private readonly bool webm;
        private readonly MatroskaBlockOutput output;
        private readonly TimeBase clock;
        private readonly ulong scale;
        private readonly long reorderTicks;
        private readonly PriorityQueue<MatroskaQueuedBlock, (long Timestamp, bool Video, long Order)> pending = new();
        private long order;
        private bool started;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        internal MatroskaWriter(Stream destination, Dictionary<int, MatroskaMuxTrack> tracks, bool webm, MediaBufferAllocator allocator)
        {
            this.tracks = tracks;
            this.webm = webm;
            bool precise = tracks.Values.Any(track => track.Codec == MatroskaStreamFormats.Ffv1CodecId);
            clock = precise ? MatroskaTrackClock.TimeBase : new(1, 1000);
            scale = (ulong)(MatroskaTrackClock.TimeBase.Denominator / clock.Denominator);
            long delay = tracks.Values.Max(track => track.CodecDelay);
            reorderTicks = new MediaTimestamp(delay, MatroskaTrackClock.TimeBase).Rescale(clock, TimestampRounding.Ceiling).Value;
            output = new(destination, tracks.Values.Any(track => track is MatroskaMuxVideo), allocator);
        }

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                if (!tracks.TryGetValue(packet.StreamIndex, out MatroskaMuxTrack? track))
                {
                    throw new InvalidDataException("The packet does not belong to a selected Matroska track.");
                }
                MatroskaMuxFrame frame = track.Prepare(packet, clock);
                bool committed = false;
                try
                {
                    if (!started)
                    {
                        await output.StartAsync(tracks.Values, webm, scale, cancellationToken).ConfigureAwait(false);
                        started = true;
                    }
                    bool video = track is MatroskaMuxVideo;
                    if (tracks.Count == 1)
                    {
                        ReadOnlyMemory<byte> alpha = frame.AlphaIndex >= 0 ? packet.GetSideData(frame.AlphaIndex).Data : default;
                        await output.WriteAsync(frame, video, packet.Data, alpha, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await DrainBeforeAsync(frame.Timestamp - reorderTicks, cancellationToken).ConfigureAwait(false);
                        Enqueue(frame, video, packet);
                    }
                    committed = true;
                }
                finally
                {
                    if (!committed) { Fault(); }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void Enqueue(MatroskaMuxFrame frame, bool video, MediaPacket packet)
        {
            MatroskaQueuedBlock block = new(frame, packet);
            bool queued = false;
            try
            {
                pending.Enqueue(block, (frame.Timestamp, video, order++));
                queued = true;
            }
            finally
            {
                if (!queued) { block.Dispose(); }
            }
        }

        private async ValueTask DrainBeforeAsync(long? exclusive, CancellationToken token)
        {
            while (pending.TryPeek(out _, out (long Timestamp, bool Video, long Order) priority) && (exclusive is null || priority.Timestamp < exclusive))
            {
                using MatroskaQueuedBlock block = pending.Dequeue();
                token.ThrowIfCancellationRequested();
                await output.WriteAsync(block.Frame, priority.Video, block.Data, block.Alpha, token).ConfigureAwait(false);
            }
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                cancellationToken.ThrowIfCancellationRequested();
                if (!started || tracks.Values.Any(track => track.LastTimestamp < 0))
                {
                    throw new InvalidDataException("Matroska output requires at least one packet for every track.");
                }
                bool committed = false;
                try
                {
                    await DrainBeforeAsync(null, cancellationToken).ConfigureAwait(false);
                    bool knownEnd = tracks.Values.All(track => track is not MatroskaMuxVideo { HasKnownEnd: false });
                    await output.CompleteAsync(scale, knownEnd, cancellationToken).ConfigureAwait(false);
                    ReleaseStorage();
                    completed = true;
                    committed = true;
                }
                finally
                {
                    if (!committed) { Fault(); }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    ReleaseStorage();
                    GC.SuppressFinalize(this);
                }
            }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("A Matroska write operation is already in progress.");
            }
        }

        private void EnsureOpen()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted) { throw new InvalidOperationException("The Matroska writer is no longer accepting packets."); }
        }

        private void Fault()
        {
            faulted = true;
            ReleaseStorage();
        }

        private void ReleaseStorage()
        {
            while (pending.TryDequeue(out MatroskaQueuedBlock item, out _)) { item.Dispose(); }
            output.Dispose();
        }
    }
}
