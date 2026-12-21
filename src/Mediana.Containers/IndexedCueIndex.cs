// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers
{
    internal class IndexedCueIndex : IContainerCueIndex
    {
        private readonly IIndexedPacketTimingReader reader;
        private readonly MediaTimestamp[] times;
        private readonly int[] packetIndices;
        private readonly EncodedStreamInfo video;
        private bool disposed;

        private IndexedCueIndex(IIndexedPacketTimingReader reader, int videoStreamIndex, MediaTimestamp[] times,
            int[] packetIndices, MediaTimestamp end)
        {
            this.reader = reader;
            VideoStreamIndex = videoStreamIndex;
            this.times = times;
            this.packetIndices = packetIndices;
            video = reader.Streams.Single(stream => stream.StreamIndex == videoStreamIndex);
            End = end;
        }

        public IReadOnlyList<EncodedStreamInfo> Streams => reader.Streams;
        public int VideoStreamIndex { get; }
        public int Count => times.Length;
        public MediaTimestamp End { get; }

        internal static IndexedCueIndex Create(IIndexedPacketTimingReader reader, int? videoStreamIndex,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(reader);
            int stream = videoStreamIndex ?? reader.Streams.FirstOrDefault(item => item.Kind == MediaKind.Video)?.StreamIndex
                ?? throw new CueIndexUnavailableException("The container does not declare a video stream.");
            EncodedStreamInfo video = reader.Streams.SingleOrDefault(item => item.StreamIndex == stream)
                ?? throw new ArgumentOutOfRangeException(nameof(videoStreamIndex));
            if (video.Kind != MediaKind.Video)
            {
                throw new ArgumentException("A cue index requires a video stream.", nameof(videoStreamIndex));
            }
            if (reader is IContainerPresentationReader presentation &&
                presentation.GetPresentationRange(stream, cancellationToken) is not null)
            {
                throw new CueIndexUnavailableException("The video stream has a presentation edit that requires the container planner.");
            }
            long declared = reader.GetPacketCount(stream);
            if (declared <= 0 || declared > int.MaxValue)
            {
                throw new CueIndexUnavailableException("The video stream has no supported indexed packets.");
            }
            int packetCount = checked((int)declared);
            List<MediaTimestamp> cueTimes = [];
            List<int> packetIndices = [];
            MediaTimestamp previous = default;
            ContainerPacketTiming last = default;
            for (int index = 0; index < packetCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                last = reader.GetPacketTiming(stream, index, cancellationToken);
                MediaTimestamp current = last.PresentationTime
                    ?? throw new CueIndexUnavailableException("The video stream has packets without presentation timestamps.");
                if (index != 0 && current.CompareTo(previous) <= 0)
                {
                    throw new CueIndexUnavailableException("The video stream presentation timestamps are not increasing.");
                }
                if (last.IsKeyFrame == true)
                {
                    cueTimes.Add(current);
                    packetIndices.Add(index);
                }
                previous = current;
            }
            if (packetIndices.Count == 0 || packetIndices[0] != 0)
            {
                throw new CueIndexUnavailableException("The video stream has no restartable opening packet.");
            }
            MediaDuration duration = last.Duration ?? video.DefaultFrameDuration
                ?? throw new CueIndexUnavailableException("The video stream has no declared final frame duration.");
            long durationValue = new MediaTimestamp(duration.Value, duration.TimeBase)
                .Rescale(previous.TimeBase, TimestampRounding.Ceiling).Value;
            MediaTimestamp end = new(checked(previous.Value + durationValue), previous.TimeBase);
            if (end.CompareTo(previous) <= 0)
            {
                throw new CueIndexUnavailableException("The video stream has an invalid final frame duration.");
            }
            return new(reader, stream, cueTimes.ToArray(), packetIndices.ToArray(), end);
        }

        public MediaTimestamp GetTime(int cue)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(cue);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cue, times.Length);
            return times[cue];
        }

        public async ValueTask<ContainerCueWindow> OpenWindowAsync(int first, int exclusive,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(first);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(exclusive, first);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(exclusive, times.Length);
            cancellationToken.ThrowIfCancellationRequested();
            MediaTimestamp start = times[first];
            MediaTimestamp end = exclusive == times.Length ? End : times[exclusive];
            int requestedFirst = packetIndices[first];
            int opening = FindOpening(requestedFirst, start, cancellationToken);
            int videoEnd = FindFirstAtOrAfter(exclusive == times.Length ? null : end, opening + 1,
                checked((int)reader.GetPacketCount(VideoStreamIndex)), VideoStreamIndex, cancellationToken);
            if (videoEnd <= requestedFirst) { videoEnd = Math.Min(packetIndices[^1] + 1, requestedFirst + 1); }
            Dictionary<int, PacketWindow> ranges = [];
            foreach (EncodedStreamInfo stream in reader.Streams)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long count = reader.GetPacketCount(stream.StreamIndex);
                if (count > int.MaxValue) { throw new CueIndexUnavailableException("A packet stream exceeds the indexed window size."); }
                int packetCount = checked((int)count);
                if (stream.StreamIndex == VideoStreamIndex)
                {
                    ranges.Add(stream.StreamIndex, new(opening, videoEnd - opening));
                    continue;
                }
                if (packetCount == 0)
                {
                    ranges.Add(stream.StreamIndex, default);
                    continue;
                }
                int streamFirst = FindFirstAtOrAfter(start, 0, packetCount, stream.StreamIndex, cancellationToken);
                streamFirst = Math.Max(0, streamFirst - 1);
                int streamEnd = FindFirstAtOrAfter(end, streamFirst, packetCount, stream.StreamIndex, cancellationToken);
                if (streamEnd <= streamFirst) { streamEnd = Math.Min(packetCount, streamFirst + 1); }
                ranges.Add(stream.StreamIndex, new(streamFirst, streamEnd - streamFirst));
            }
            IndexedCueWindowReader window = new(reader, ranges);
            return new(window, requestedFirst - opening, videoEnd - requestedFirst);
        }

        public ValueTask DisposeAsync()
        {
            if (!disposed)
            {
                disposed = true;
                return reader.DisposeAsync();
            }
            return ValueTask.CompletedTask;
        }

        private int FindOpening(int first, MediaTimestamp start, CancellationToken cancellationToken)
        {
            ContainerSeekPoint? seek = reader.FindSeekPoint(VideoStreamIndex, start, first + 1, cancellationToken);
            if (seek is not ContainerSeekPoint point || point.PacketIndex < 0 || point.PacketIndex > first)
            {
                return first;
            }
            return checked((int)point.PacketIndex);
        }

        private int FindFirstAtOrAfter(MediaTimestamp? target, int low, int high, int streamIndex,
            CancellationToken cancellationToken)
        {
            if (target is null) { return high; }
            while (low < high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int middle = low + (high - low) / 2;
                MediaTimestamp? time = reader.GetPacketTiming(streamIndex, middle, cancellationToken).PresentationTime;
                if (time is null || time.Value.CompareTo(target.Value) < 0) { low = middle + 1; }
                else { high = middle; }
            }
            return low;
        }

        private readonly record struct PacketWindow(int First, int Count);

        private class IndexedCueWindowReader(IIndexedPacketTimingReader source, IReadOnlyDictionary<int, PacketWindow> ranges)
            : IIndexedPacketTimingReader, IIndexedDecodeTimingReader, IIndexedPresentationTimingReader
        {
            public ContainerInfo Info => source.Info;
            public IReadOnlyList<EncodedStreamInfo> Streams => source.Streams;

            public ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default) =>
                throw new NotSupportedException("A cue window supports indexed packet access only.");

            public long GetPacketCount(int streamIndex) => GetRange(streamIndex).Count;

            public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
                CancellationToken cancellationToken = default)
            {
                PacketWindow range = GetRange(streamIndex);
                long before = Math.Min(beforePacketIndex, range.Count);
                ContainerSeekPoint? point = source.FindSeekPoint(streamIndex, target, range.First + before, cancellationToken);
                if (point is not ContainerSeekPoint result || result.PacketIndex < range.First || result.PacketIndex >= range.First + range.Count)
                {
                    return null;
                }
                return result with { PacketIndex = result.PacketIndex - range.First };
            }

            public ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex,
                CancellationToken cancellationToken = default)
            {
                PacketWindow range = GetRange(streamIndex);
                ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, range.Count);
                return source.ReadPacketAtAsync(streamIndex, checked(range.First + packetIndex), cancellationToken);
            }

            public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex,
                CancellationToken cancellationToken = default) =>
                source.GetPacketTiming(streamIndex, Map(streamIndex, packetIndex), cancellationToken);

            public MediaTimestamp? GetDecodeTime(int streamIndex, long packetIndex,
                CancellationToken cancellationToken = default)
            {
                long mapped = Map(streamIndex, packetIndex);
                return source is IIndexedDecodeTimingReader decode
                    ? decode.GetDecodeTime(streamIndex, mapped, cancellationToken)
                    : source.GetPacketTiming(streamIndex, mapped, cancellationToken).DecodeTime;
            }

            public MediaDuration? GetPresentationDuration(int streamIndex, long packetIndex,
                CancellationToken cancellationToken = default)
            {
                long mapped = Map(streamIndex, packetIndex);
                return source is IIndexedPresentationTimingReader presentation
                    ? presentation.GetPresentationDuration(streamIndex, mapped, cancellationToken)
                    : source.GetPacketTiming(streamIndex, mapped, cancellationToken).Duration;
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            private PacketWindow GetRange(int streamIndex) => ranges.TryGetValue(streamIndex, out PacketWindow range)
                ? range : throw new ArgumentOutOfRangeException(nameof(streamIndex));

            private long Map(int streamIndex, long packetIndex)
            {
                PacketWindow range = GetRange(streamIndex);
                ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(packetIndex, range.Count);
                return checked(range.First + packetIndex);
            }
        }
    }
}
