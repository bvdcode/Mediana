// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>A sparse AVC copy schedule. Borrows the cue index. Each operation materializes only
    /// its local packet index, checks both cuts and releases the index before returning.</summary>
    public class HlsDeferredVodPlan
    {
        private readonly IContainerCueIndex index;
        private readonly MediaBufferAllocator allocator;
        private readonly HlsVodOptions options;
        private readonly int[] cuts;
        private readonly MediaTimeRange presentation;
        private int busy;

        internal HlsDeferredVodPlan(IContainerCueIndex index, MediaBufferAllocator allocator, HlsVodOptions options,
            CancellationToken token)
        {
            this.index = index;
            this.allocator = allocator;
            this.options = options;
            if (index.Count <= 0) { throw new NotSupportedException("No video cues are available."); }
            presentation = new(index.GetTime(0), index.End);
            TimeBase clock = presentation.Start.TimeBase;
            MediaDuration target = options.Planning.TargetDuration;
            long interval = new MediaTimestamp(target.Value, target.TimeBase).Rescale(clock, TimestampRounding.Ceiling).Value;
            long limit = options.MaximumSegmentDuration is MediaDuration maximum
                ? new MediaTimestamp(maximum.Value, maximum.TimeBase).Rescale(clock, TimestampRounding.Floor).Value : long.MaxValue;
            List<int> boundaries = [0];
            List<HlsVideoWindow> windows = [];
            MediaTimestamp start = presentation.Start;
            MediaTimestamp previous = start;
            for (int i = 1; i <= index.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                MediaTimestamp next = i == index.Count ? index.End : index.GetTime(i);
                if (next.TimeBase != clock || next.Value <= previous.Value)
                {
                    throw new InvalidDataException("Video cues require increasing presentation times on one clock.");
                }
                if (next.Value - previous.Value > limit)
                {
                    throw new NotSupportedException("A video cue interval exceeds the maximum segment duration.");
                }
                if (next.Value - start.Value > limit) { Cut(i - 1, previous); }
                if (i == index.Count || next.Value - start.Value >= interval) { Cut(i, next); }
                previous = next;
            }
            cuts = boundaries.ToArray();
            Windows = windows.AsReadOnly();

            void Cut(int number, MediaTimestamp end)
            {
                if (windows.Count >= options.Planning.MaximumSegments)
                {
                    throw new NotSupportedException("The video segment count exceeds the configured limit.");
                }
                windows.Add(new(windows.Count, start, new(checked(end.Value - start.Value), clock)));
                boundaries.Add(number);
                start = end;
            }
        }

        public IReadOnlyList<HlsVideoWindow> Windows { get; }

        /// <summary>Uses declared cue times. Each independent request restarts its transport counters.</summary>
        public string CreateMediaPlaylist(Func<int, string> segmentUri, int maximumUriCharacters = int.MaxValue) =>
            HlsVodPlaylist.Create(Windows, static window => window.Duration, segmentUri, maximumUriCharacters, resetTransport: true);

        public ValueTask<string> CreateMasterPlaylistAsync(string playlistUri, long bandwidth, long? averageBandwidth = null,
            int? displayWidth = null, int? displayHeight = null, CancellationToken cancellationToken = default) =>
            UseWindowAsync(0, plan => ValueTask.FromResult(plan.CreateMasterPlaylist(playlistUri, bandwidth, averageBandwidth,
                displayWidth, displayHeight)), cancellationToken);

        public ValueTask<MpegTsSizeEstimate> EstimateSizeAsync(int number, CancellationToken cancellationToken = default) =>
            UseWindowAsync(number, static plan => ValueTask.FromResult(plan.Segments[0].Size), cancellationToken);

        public async ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(destination);
            HlsMediaSegment segment = await UseWindowAsync(number, plan => plan.WriteSegmentAsync(0, destination, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            return segment with { Number = number };
        }

        private async ValueTask<T> UseWindowAsync<T>(int number, Func<HlsVodPlan, ValueTask<T>> operation, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(number);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, Windows.Count);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Requests on a shared cue index must not overlap.");
            }
            try
            {
                token.ThrowIfCancellationRequested();
                await using ContainerCueWindow packets = await index.OpenWindowAsync(cuts[number], cuts[number + 1], token)
                    .ConfigureAwait(false);
                HlsCueSelection selected = new(packets, Windows[number], presentation, number == Windows.Count - 1);
                HlsVodPlan plan = await HlsVodPlanner.ResolveAsync(selected, allocator, options, token).ConfigureAwait(false);
                return await operation(plan).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }
}
