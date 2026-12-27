// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>Common measurements for one immutable TS rendition. Serialize calls on a shared plan.</summary>
    public abstract partial class HlsVodSchedule
    {
        private long[]? lengths;

        private protected HlsVodSchedule(long? maximumOutputBytes) => MaximumOutputBytes = maximumOutputBytes;

        public abstract bool CopiesVideo { get; }
        public abstract bool CopiesAudio { get; }
        public abstract string CreateMediaPlaylist(Func<int, string> segmentUri, int maximumUriCharacters = int.MaxValue);
        public abstract int SegmentCount { get; }
        public abstract long TargetDurationSeconds { get; }
        private protected abstract MediaDuration DurationAt(int number);
        private protected abstract long? ProjectBytes(int number);
        private protected abstract ValueTask<string> GetCodecsAsync(CancellationToken token);

        public abstract ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination,
            CancellationToken cancellationToken = default);

        private protected HlsMediaSegment Record(HlsMediaSegment segment)
        {
            lengths ??= new long[SegmentCount];
            lengths[segment.Number] = segment.ByteLength;
            return segment;
        }

        /// <summary>Use actual TS lengths where available and index projections elsewhere.
        /// Does not read media. Without a projection, at least one measured segment is required.</summary>
        public HlsVodBandwidth CalculateBandwidth(CancellationToken cancellationToken = default) =>
            Calculate(cancellationToken) ?? throw new NotSupportedException(
                "The rendition has no size projection. Use EstimateBandwidthAsync to measure a representative segment.");

        /// <summary>Measure one complete segment if no rate can be inferred from the index or previous writes.</summary>
        public ValueTask<HlsVodBandwidth> EstimateBandwidthAsync(CancellationToken cancellationToken = default) =>
            EstimateBandwidthAsync(null, cancellationToken);

        private async ValueTask<HlsVodBandwidth> EstimateBandwidthAsync(Func<CancellationToken, ValueTask>? measure,
            CancellationToken token)
        {
            if (Calculate(token) is HlsVodBandwidth known) { return known; }
            if (measure is null)
            {
                await WriteSegmentAsync(0, Stream.Null, token).ConfigureAwait(false);
            }
            else
            {
                await measure(token).ConfigureAwait(false);
            }
            return CalculateBandwidth(token);
        }

        public ValueTask<HlsVariant> CreateVariantAsync(string playlistUri, int? displayWidth = null,
            int? displayHeight = null, CancellationToken cancellationToken = default) =>
            CreateVariantAsync(playlistUri, displayWidth, displayHeight, null, cancellationToken);

        private async ValueTask<HlsVariant> CreateVariantAsync(string playlistUri, int? displayWidth, int? displayHeight,
            Func<CancellationToken, ValueTask>? measure, CancellationToken cancellationToken)
        {
            HlsUri.Validate(playlistUri, int.MaxValue);
            string codecs = await GetCodecsAsync(cancellationToken).ConfigureAwait(false);
            HlsVodBandwidth rates = await EstimateBandwidthAsync(measure, cancellationToken).ConfigureAwait(false);
            return new(playlistUri, codecs, rates.Peak, rates.Average, displayWidth, displayHeight);
        }

        public ValueTask<string> CreateMasterPlaylistAsync(string playlistUri, CancellationToken cancellationToken = default) =>
            CreateMasterPlaylistAsync(playlistUri, null, cancellationToken);

        internal async ValueTask<string> CreateMasterPlaylistAsync(string playlistUri, Func<CancellationToken, ValueTask>? measure,
            CancellationToken cancellationToken) =>
            HlsMasterPlaylist.Create([await CreateVariantAsync(playlistUri, null, null, measure, cancellationToken).ConfigureAwait(false)]);

        private HlsVodBandwidth? Calculate(CancellationToken token)
        {
            SegmentSizeEstimate? estimate = CollectSegmentSizes(token);
            if (estimate is null)
            {
                return null;
            }

            HlsBandwidthOptions options = new()
            {
                PeakMode = HlsPeakBandwidthMode.EstimateShortPresentation
            };
            (long peak, long average, bool hasWindow) = HlsBandwidth.Calculate(estimate.Value.Sizes.Length, DurationAt,
                i => estimate.Value.Sizes[i],
                TargetDurationSeconds, options, token);
            return new(peak, average, estimate.Value.MeasuredCount, SegmentCount, hasWindow);
        }

        private SegmentSizeEstimate? CollectSegmentSizes(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            long[] sizes = new long[SegmentCount];
            int measured = 0;
            Int128 measuredBytes = 0;
            Int128 measuredDuration = 0;
            bool incomplete = false;
            for (int i = 0; i < sizes.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (lengths?[i] is > 0)
                {
                    sizes[i] = lengths[i];
                    measuredBytes += sizes[i];
                    measuredDuration += DurationAt(i).Value;
                    measured++;
                }
                else if (ProjectBytes(i) is long bytes)
                {
                    sizes[i] = bytes;
                }
                else
                {
                    incomplete = true;
                }
            }
            if (incomplete)
            {
                if (measured == 0)
                {
                    return null;
                }
                FillMissingSizes(sizes, measuredBytes, measuredDuration, token);
            }
            return new(sizes, measured);
        }

        private void FillMissingSizes(long[] sizes, Int128 measuredBytes, Int128 measuredDuration, CancellationToken token)
        {
            for (int i = 0; i < sizes.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (sizes[i] != 0)
                {
                    continue;
                }
                Int128 scaled = checked(measuredBytes * DurationAt(i).Value);
                sizes[i] = checked((long)(1 + (scaled - 1) / measuredDuration));
            }
        }

        private readonly record struct SegmentSizeEstimate(long[] Sizes, int MeasuredCount);
    }
}
