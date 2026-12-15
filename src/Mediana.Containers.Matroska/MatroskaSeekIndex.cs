// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaSeekIndex(IRandomAccessByteSource source, MediaBufferAllocator allocator,
        MatroskaReadOptions options, MatroskaDocument document, MatroskaClusterDirectory directory) : IContainerSeekIndex
    {
        private bool disposed;

        public ContainerInfo Info { get; } = MatroskaReader.CreateInfo(document.Metadata, document.Tracks, null, document.Header.DocumentType);
        public IReadOnlyList<EncodedStreamInfo> Streams { get; } = Array.AsReadOnly(document.Configurations.Select(item => item.Stream).ToArray());

        public ValueTask<IIndexedPacketTimingReader> OpenFullAsync(CancellationToken cancellationToken = default) =>
            BuildAsync(0, directory.Count, cancellationToken);

        public async ValueTask<IIndexedPacketTimingReader> OpenVideoWindowAsync(int streamIndex, MediaTimeRange interval,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, Streams.Count);
            if (Streams[streamIndex].Kind != MediaKind.Video || interval.Duration.Value <= 0)
            {
                throw new ArgumentException("A video window requires a video track and a positive interval.");
            }
            MatroskaTrack track = document.Tracks[streamIndex];
            if (directory.Count == 0 || track.Timing.TimestampScale != 1)
            {
                return await OpenFullAsync(cancellationToken).ConfigureAwait(false);
            }
            ulong start = ToTicks(interval.Start, track);
            ulong end = ToTicks(interval.End, track);
            int? before = directory.FindCue(track.Number, start, false, cancellationToken);
            int? after = directory.FindCue(track.Number, end, true, cancellationToken);
            using MatroskaMetadataReader metadata = new(source, allocator, options.MetadataLimits, document.Header.MaximumSizeWidth);
            int first = before ?? await directory.FindClusterAsync(metadata, start, cancellationToken).ConfigureAwait(false);
            int last = after - 1 ?? await directory.FindClusterAsync(metadata, end, cancellationToken).ConfigureAwait(false);
            last = Math.Max(first, last);
            while (true)
            {
                IIndexedPacketTimingReader window = await BuildAsync(first, last + 1, cancellationToken, streamIndex).ConfigureAwait(false);
                bool accepted = false;
                try
                {
                    long count = window.GetPacketCount(streamIndex);
                    ContainerSeekPoint? point = count == 0 ? null : window.FindSeekPoint(streamIndex, interval.Start, count, cancellationToken);
                    if (first > 0 && (point is null || point.Value.PresentationTime.CompareTo(interval.Start) > 0 ||
                        window.GetPacketTiming(streamIndex, point.Value.PacketIndex, cancellationToken).IsKeyFrame != true))
                    {
                        first = Math.Max(0, first - (last - first + 1));
                        continue;
                    }
                    if (last < directory.Count - 1 && !CoversEnd(window, streamIndex, count, interval.End, cancellationToken))
                    {
                        last = (int)Math.Min(directory.Count - 1L, last + (long)(last - first) + 1);
                        continue;
                    }
                    accepted = true;
                    return window;
                }
                finally
                {
                    if (!accepted) { await window.DisposeAsync().ConfigureAwait(false); }
                }
            }
        }

        private static bool CoversEnd(IIndexedPacketTimingReader window, int stream, long count,
            MediaTimestamp end, CancellationToken token)
        {
            if (count == 0) { return false; }
            ContainerPacketTiming packet = window.GetPacketTiming(stream, count - 1, token);
            if (packet.PresentationTime is not MediaTimestamp last) { return false; }
            if (last.CompareTo(end) >= 0) { return true; }
            return packet.Duration is MediaDuration duration && duration.TimeBase == last.TimeBase &&
                new MediaTimestamp(checked(last.Value + duration.Value), last.TimeBase).CompareTo(end) >= 0;
        }

        private ulong ToTicks(MediaTimestamp timestamp, MatroskaTrack track)
        {
            Int128 nanos = timestamp.Rescale(MatroskaTrackClock.TimeBase, TimestampRounding.Floor).Value;
            nanos += track.Timing.CodecDelayNanoseconds;
            return nanos <= 0 ? 0 : checked((ulong)(nanos / document.Metadata.Info.TimestampScale));
        }

        private async ValueTask<IIndexedPacketTimingReader> BuildAsync(int first, int exclusive, CancellationToken token, int? videoStream = null)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            MatroskaCodecConfiguration[] configurations = document.Configurations.ToArray();
            using MatroskaPacketIndexBuilder builder = new(source, allocator, document.Tracks, options.IndexOptions,
                options.MetadataLimits, document.Header.MaximumSizeWidth, new(options.MaxElements), configurations, token, videoStream);
            for (int index = first; index < exclusive; index++)
            {
                await builder.ReadClusterAsync(directory[index], document.Segment, token).ConfigureAwait(false);
            }
            return MatroskaReader.CreateIndexed(source, allocator, options, document, builder.Complete(token), configurations, token);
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
