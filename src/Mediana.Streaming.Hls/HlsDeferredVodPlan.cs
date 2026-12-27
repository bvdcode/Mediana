// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>A sparse AVC copy schedule. Borrows the cue index. Cue estimates use only declarations. Packet
    /// verification and writing materialize and release the requested window on each call.</summary>
    public class HlsDeferredVodPlan : HlsVodSchedule
    {
        private readonly IContainerCueIndex index;
        private readonly MediaBufferAllocator allocator;
        private readonly HlsVodOptions options;
        private readonly int[] cuts;
        private readonly MediaTimeRange presentation;
        private readonly Dictionary<int, MpegTsSizeEstimate> bounds = [];
        private HlsCueSizeEstimator? estimator;
        private string? codecs;
        private int busy;

        internal HlsDeferredVodPlan(IContainerCueIndex index, MediaBufferAllocator allocator, HlsVodOptions options,
            CancellationToken token) : base(options.Transport.MaximumOutputBytes)
        {
            this.index = index;
            this.allocator = allocator;
            this.options = options;
            if (index.Count <= 0) { throw new CueIndexUnavailableException("No video cues are available."); }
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
                    throw new CueIndexUnavailableException("A video cue interval exceeds the maximum segment duration.");
                }
                if (next.Value - start.Value > limit) { Cut(i - 1, previous); }
                if (i == index.Count || next.Value - start.Value >= interval) { Cut(i, next); }
                previous = next;
            }
            cuts = boundaries.ToArray();
            Windows = windows.AsReadOnly();
            TargetDurationSeconds = HlsVodPlaylist.GetTargetDuration(Windows, static window => window.Duration, null);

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
        public override bool CopiesVideo => true;
        public override bool CopiesAudio => options.AudioStreamIndex.HasValue && AudioEncoding is null;
        public override int SegmentCount => Windows.Count;
        public override long TargetDurationSeconds { get; }
        private protected override MediaDuration DurationAt(int number) => Windows[number].Duration;
        private protected override long? ProjectBytes(int number) =>
            KnownBound(number)?.MaximumBytes ?? EstimateSizeFromCues(number).EstimatedMaximumBytes;
        private protected override MpegTsSizeEstimate? KnownBound(int number) =>
            bounds.TryGetValue(number, out MpegTsSizeEstimate size) ? size : null;
        private protected override ValueTask<MpegTsSizeEstimate> InspectAsync(int number, CancellationToken token) =>
            UseWindowAsync(number, static plan => ValueTask.FromResult(plan.Segments[0].Size), token, inspectSize: true);
        private protected override ValueTask<string> GetCodecsAsync(CancellationToken token) =>
            codecs is not null ? ValueTask.FromResult(codecs)
                : UseWindowAsync(0, static plan => ValueTask.FromResult(plan.Codecs), token);

        public HlsAacEncoding? AudioEncoding => HlsTrackPlanner.ResolveAudio(HlsTrackPlanner.SelectAudio(index.Streams, options),
            allocator, options, out _, declarationsOnly: true);

        /// <summary>Uses declared cue times. Each independent request restarts its transport counters.</summary>
        public override string CreateMediaPlaylist(Func<int, string> segmentUri, int maximumUriCharacters = int.MaxValue) =>
            HlsVodPlaylist.Create(Windows, static window => window.Duration, segmentUri, maximumUriCharacters, resetTransport: true);

        public ValueTask<string> CreateMasterPlaylistAsync(string playlistUri, long bandwidth, long? averageBandwidth = null,
            int? displayWidth = null, int? displayHeight = null, CancellationToken cancellationToken = default) =>
            UseWindowAsync(0, plan => ValueTask.FromResult(plan.CreateMasterPlaylist(playlistUri, bandwidth, averageBandwidth,
                displayWidth, displayHeight)), cancellationToken);

        /// <summary>Estimate a segment from cue positions and track declarations without opening a packet window.</summary>
        public HlsCueSizeEstimate EstimateSizeFromCues(int number)
        {
            Enter(number);
            try
            {
                int first = cuts[number];
                int exclusive = cuts[number + 1];
                if (index.GetByteExtent(first, exclusive) is not ContainerCueExtent extent)
                {
                    return new(number, null, null);
                }
                if (extent.MediaBytes <= 0 || extent.MediaBytes > extent.WindowBytes)
                {
                    throw new InvalidDataException("The cue index returned an invalid source extent.");
                }
                estimator ??= new(index, allocator, options, presentation);
                return estimator.Estimate(Windows[number], exclusive - first, extent);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        /// <summary>Screen the schedule in order using only the open cue index. No segment data is read.</summary>
        public IEnumerable<HlsCueSizeEstimate> EstimateSizesFromCues(CancellationToken cancellationToken = default)
        {
            for (int i = 0; i < Windows.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return EstimateSizeFromCues(i);
            }
        }

        /// <summary>Largest projected segment size, or null if any segment lacks an estimate.</summary>
        public long? EstimateMaximumSizeFromCues(CancellationToken cancellationToken = default)
        {
            long maximum = 0;
            foreach (HlsCueSizeEstimate estimate in EstimateSizesFromCues(cancellationToken))
            {
                if (estimate.EstimatedMaximumBytes is not long bytes) { return null; }
                maximum = Math.Max(maximum, bytes);
            }
            return maximum;
        }

        /// <summary>Resolve the local packet index and validate copy constraints before returning a transport bound.</summary>
        public ValueTask<MpegTsSizeEstimate> EstimateSizeAsync(int number, CancellationToken cancellationToken = default) =>
            UseWindowAsync(number, static plan => ValueTask.FromResult(plan.Segments[0].Size), cancellationToken);

        public override async ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(destination);
            HlsMediaSegment segment = await UseWindowAsync(number, plan => plan.WriteSegmentAsync(0, destination, cancellationToken),
                cancellationToken, prepareAudio: true).ConfigureAwait(false);
            return Record(segment with { Number = number });
        }

        private void Enter(int number)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(number);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, Windows.Count);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Requests on a shared cue index must not overlap.");
            }
        }

        private async ValueTask<T> UseWindowAsync<T>(int number, Func<HlsVodPlan, ValueTask<T>> operation, CancellationToken token,
            bool inspectSize = false, bool prepareAudio = false)
        {
            Enter(number);
            try
            {
                HlsCueRange range = new(cuts[number], cuts[number + 1], index.Count);
                while (true)
                {
                    (bool retry, T? result) = await ExecuteWindowAttemptAsync(number, range, operation, token,
                        inspectSize, prepareAudio).ConfigureAwait(false);
                    if (!retry)
                    {
                        return result!;
                    }
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<(bool Retry, T? Result)> ExecuteWindowAttemptAsync<T>(int number, HlsCueRange range,
            Func<HlsVodPlan, ValueTask<T>> operation, CancellationToken token, bool inspectSize, bool prepareAudio)
        {
            token.ThrowIfCancellationRequested();
            await using ContainerCueWindow packets = await index.OpenWindowAsync(range.Opening, range.End, token)
                .ConfigureAwait(false);
            HlsCueSelection selected = range.Select(packets, Windows[number], presentation);
            HlsVodPlan plan = await HlsVodPlanner.ResolveAsync(selected, allocator, options, token, inspectSize)
                .ConfigureAwait(false);
            if (prepareAudio && plan.ExtendAudioWindow(range, token))
            {
                return (true, default);
            }
            codecs ??= plan.Codecs;
            bounds[number] = plan.Segments[0].Size;
            return (false, await operation(plan).ConfigureAwait(false));
        }
    }
}
