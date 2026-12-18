// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaCueIndex : IContainerCueIndex
    {
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly MatroskaReadOptions options;
        private readonly MatroskaDocument document;
        private readonly MatroskaClusterDirectory directory;
        private readonly MatroskaTrackClock clock;
        private readonly long mediaEnd;
        private bool disposed;

        public MatroskaCueIndex(IRandomAccessByteSource source, MediaBufferAllocator allocator, int videoStreamIndex,
            MatroskaReadOptions options, MatroskaDocument document, MatroskaClusterDirectory directory, CancellationToken token)
        {
            this.source = source;
            this.allocator = allocator;
            this.options = options;
            this.document = document;
            this.directory = directory;
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(videoStreamIndex, document.Tracks.Count);
            MatroskaTrack track = document.Tracks[videoStreamIndex];
            MatroskaSegmentInfo info = document.Metadata.Info;
            if (track.Type != 1 || track.Timing.TimestampScale != 1 || info.Duration is not double ticks)
            {
                throw new CueIndexUnavailableException("Deferred cues require a video track on the segment clock and a declared duration.");
            }
            VideoStreamIndex = videoStreamIndex;
            clock = new(info.TimestampScale, track.Timing);
            mediaEnd = directory.TrailingCuesOffset ?? document.Segment.EndOffset ?? source.Length!.Value;
            Count = directory.SelectTrack(track.Number, mediaEnd, token);
            MediaDuration duration = MatroskaTrackClock.GetSegmentDuration(ticks, info.TimestampScale);
            End = new(duration.Value, duration.TimeBase);
            if (End.CompareTo(GetTime(Count - 1)) <= 0)
            {
                throw new InvalidDataException("The Matroska duration must extend beyond the last video cue.");
            }
            Streams = Array.AsReadOnly(document.Configurations.Select(item => item.Stream).ToArray());
        }

        public IReadOnlyList<EncodedStreamInfo> Streams { get; }
        public int VideoStreamIndex { get; }
        public int Count { get; }
        public MediaTimestamp End { get; }

        public MediaTimestamp GetTime(int cue)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(cue);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cue, Count);
            return clock.GetPresentationTime(directory.GetCue(cue).Time, 0);
        }

        public ContainerCueExtent? GetByteExtent(int first, int exclusive)
        {
            (long start, long end) = LocateWindow(first, exclusive);
            long mediaStart = first == 0 ? directory.FirstCluster : directory.GetCue(first).Offset;
            long mediaStop = end;
            if (exclusive < Count)
            {
                MatroskaCuePoint cut = directory.GetCue(exclusive);
                // CueRelativePosition excludes the four-byte Cluster ID and its variable-width size.
                // Without a block position keep the entire boundary cluster, even for shared offsets.
                int header = sizeof(uint) + document.Header.MaximumSizeWidth;
                long available = end - cut.Offset - header;
                if (available > 0 && cut.RelativePosition is ulong position && position < (ulong)available)
                {
                    mediaStop = cut.Offset + header + (long)position;
                }
            }
            return new(end - start, mediaStop - mediaStart);
        }

        private (long Start, long End) LocateWindow(int first, int exclusive)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(first);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(exclusive, first);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(exclusive, Count);

            // Keep the preceding restart for preroll and the entire cluster at the far cut.
            long start = first == 0 ? directory.FirstCluster : directory.GetCue(first - 1).Offset;
            if (exclusive == Count) { return (start, mediaEnd); }
            long last = directory.GetCue(exclusive).Offset;
            int low = exclusive + 1;
            if (low < Count && directory.GetCue(low).Offset != last) { return (start, directory.GetCue(low).Offset); }
            int high = Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (directory.GetCue(mid).Offset == last) { low = mid + 1; }
                else { high = mid; }
            }
            return (start, low == Count ? mediaEnd : directory.GetCue(low).Offset);
        }

        public async ValueTask<ContainerCueWindow> OpenWindowAsync(int first, int exclusive,
            CancellationToken cancellationToken = default)
        {
            (long start, long end) = LocateWindow(first, exclusive);
            cancellationToken.ThrowIfCancellationRequested();
            MatroskaCodecConfiguration[] configurations = document.Configurations.ToArray();
            MatroskaElementBudget budget = new(options.MaxElements);
            int width = document.Header.MaximumSizeWidth;
            using MatroskaSegmentReader segments = new(source, allocator, width, budget);
            using MatroskaPacketIndexBuilder builder = new(source, allocator, document.Tracks, options.IndexOptions,
                options.MetadataLimits, width, budget, configurations, cancellationToken);
            await builder.ReadClustersAsync(segments, document.Segment with { EndOffset = end }, start, cancellationToken)
                .ConfigureAwait(false);
            MatroskaReader reader = MatroskaReader.CreateIndexed(source, allocator, options, document,
                builder.Complete(cancellationToken, partialWindow: true), configurations, cancellationToken);
            bool transferred = false;
            try
            {
                int from = reader.LocateCuePacket(VideoStreamIndex, GetTime(first), cancellationToken);
                int to = exclusive == Count ? checked((int)reader.GetPacketCount(VideoStreamIndex))
                    : reader.LocateCuePacket(VideoStreamIndex, GetTime(exclusive), cancellationToken);
                if (to <= from || first == 0 && from != 0)
                {
                    throw new InvalidDataException("The Matroska video cues do not cover the requested packet range.");
                }
                transferred = true;
                return new(reader, from, to - from);
            }
            finally
            {
                if (!transferred) { await reader.DisposeAsync().ConfigureAwait(false); }
            }
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            directory.Dispose();
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
