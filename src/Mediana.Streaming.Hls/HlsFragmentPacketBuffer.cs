// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal class HlsFragmentPacketBuffer(Mp4VideoTrackDefinition track, IReadOnlyList<Mp4TrackDefinition> tracks, Stream destination,
        MediaBufferAllocator allocator, uint sequence, HlsVideoWindow window) : IContainerWriter
    {
        private readonly Mp4EncodedFragmentPacketWriter output = new(tracks, sequence, destination, allocator);
        private bool first = true;
        private readonly H264RandomAccessInspector inspector = new(track.Stream);
        private bool completed;
        private bool disposed;
        private readonly long windowEnd = ExactTrackTime(window.End, track.TimeBase);
        private long end = ExactTrackTime(window.Start, track.TimeBase);
        private PriorityQueue<long, long>? reordered;

        public long BytesWritten { get; private set; }

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (completed) { throw new InvalidOperationException("The fragment buffer is complete."); }
            if (packet.StreamIndex != track.Stream.StreamIndex)
            {
                await output.WritePacketAsync(packet, cancellationToken).ConfigureAwait(false);
                return;
            }
            if (first && !inspector.IsIdr(packet, cancellationToken))
            {
                throw new InvalidDataException("The encoded HLS segment does not begin with an independently decodable AVC IDR picture.");
            }
            AddPresentation(packet);
            await output.WritePacketAsync(packet, cancellationToken).ConfigureAwait(false);
            first = false;
        }

        private void AddPresentation(MediaPacket packet)
        {
            if (packet.PresentationTime is not MediaTimestamp timestamp || packet.Duration is not MediaDuration duration || duration.Value == 0)
            {
                throw new InvalidDataException("An HLS video fragment requires timestamped frames with positive duration.");
            }
            long start = ExactTrackTime(timestamp, track.TimeBase);
            long next = checked(start + ExactTrackTime(new(duration.Value, duration.TimeBase), track.TimeBase));
            if (start < end || next > windowEnd || (first && start != end))
            {
                throw new InvalidDataException("The encoded frame overlaps another frame or extends beyond its HLS window.");
            }
            if (start > end)
            {
                (reordered ??= new()).Enqueue(next, start);
                return;
            }
            end = next;
            while (reordered is not null && reordered.TryPeek(out long frameEnd, out long frameStart) && frameStart <= end)
            {
                if (frameStart != end)
                {
                    throw new InvalidDataException("The encoded frame overlaps another frame in its HLS window.");
                }
                reordered.Dequeue();
                end = frameEnd;
            }
        }

        private static long ExactTrackTime(MediaTimestamp time, TimeBase clock)
        {
            if (time.TimeBase == clock)
            {
                return time.Value;
            }
            MediaTimestamp exact = time.Rescale(clock, TimestampRounding.TowardZero);
            if (time != exact)
            {
                throw new InvalidDataException("HLS video timing must be exact on the output track clock.");
            }
            return exact.Value;
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed) { throw new InvalidOperationException("The fragment buffer is complete."); }
            if (end != windowEnd) { throw new InvalidDataException("The encoded video does not fill its HLS window."); }
            completed = true;
            await output.CompleteAsync(cancellationToken).ConfigureAwait(false);
            BytesWritten = output.BytesWritten;
        }

        public ValueTask DisposeAsync()
        {
            if (!disposed)
            {
                disposed = true;
                return output.DisposeAsync();
            }
            return ValueTask.CompletedTask;
        }
    }
}
