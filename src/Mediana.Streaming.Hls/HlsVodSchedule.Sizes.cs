// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.MpegTs;
using Mediana.IO;

namespace Mediana.Streaming.Hls
{
    public abstract partial class HlsVodSchedule
    {
        /// <summary>Configured writer limit for each transport segment.</summary>
        public long? MaximumOutputBytes { get; }

        private protected abstract MpegTsSizeEstimate? KnownBound(int number);

        private protected virtual ValueTask<MpegTsSizeEstimate> InspectAsync(int number, CancellationToken token) =>
            throw new InvalidOperationException("The packet index is already complete.");

        /// <summary>Check the planned writer limit or a stricter proposed limit, stopping at the first problem.
        /// Inspect the first, unknown and potentially oversized cue intervals. Set verifyAll to require
        /// packet bounds throughout. A window budget limits additional reads. This operation never writes media.</summary>
        public async ValueTask<HlsSegmentSizeCheck> CheckSegmentSizesAsync(long? maximumBytes = null,
            int? maximumPacketWindows = null, bool verifyAll = false, CancellationToken cancellationToken = default)
        {
            if (maximumBytes is <= 0) { throw new ArgumentOutOfRangeException(nameof(maximumBytes)); }
            if (maximumPacketWindows is < 0) { throw new ArgumentOutOfRangeException(nameof(maximumPacketWindows)); }
            if (maximumBytes is null && MaximumOutputBytes is null)
            {
                throw new ArgumentException("Specify a segment byte limit or configure MaximumOutputBytes.", nameof(maximumBytes));
            }
            long limit = Math.Min(maximumBytes ?? long.MaxValue, MaximumOutputBytes ?? long.MaxValue);
            int verified = 0;
            int estimated = 0;
            int opened = 0;
            for (int i = 0; i < SegmentCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (lengths?[i] is > 0)
                {
                    if (lengths[i] > limit)
                    {
                        return Problem(HlsSegmentSizeStatus.MeasuredExcess, lengths[i], "The measured MPEG-TS size exceeds the limit.");
                    }
                    verified++;
                    continue;
                }

                MpegTsSizeEstimate? bound = KnownBound(i);
                if (bound is null)
                {
                    try
                    {
                        if (i != 0 && !verifyAll && ProjectBytes(i) is long projection && projection <= limit)
                        {
                            estimated++;
                            continue;
                        }
                        if (opened == maximumPacketWindows)
                        {
                            return Problem(HlsSegmentSizeStatus.InspectionLimitReached, null,
                                "The remaining packet window budget does not allow verification.");
                        }
                        opened++;
                        bound = await InspectAsync(i, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception error) when (MediaReadErrors.Classify(error) is
                        MediaReadErrorKind.InvalidData or MediaReadErrorKind.Unsupported)
                    {
                        return Problem(HlsSegmentSizeStatus.InvalidSegment, null, error.Message);
                    }
                }
                if (bound.Value.MaximumBytes is not long bytes)
                {
                    return Problem(HlsSegmentSizeStatus.Unknown, null, "No packet-based MPEG-TS bound is available.");
                }
                if (bytes > limit)
                {
                    return Problem(HlsSegmentSizeStatus.BoundExceedsLimit, bytes,
                        "The packet upper bound exceeds the limit. The actual output might still fit.");
                }
                verified++;

                HlsSegmentSizeCheck Problem(HlsSegmentSizeStatus status, long? size, string reason) =>
                    new(status, limit, verified, estimated, opened, i, size, reason);
            }
            HlsSegmentSizeStatus result = estimated == 0 ? HlsSegmentSizeStatus.Verified : HlsSegmentSizeStatus.Estimated;
            return new(result, limit, verified, estimated, opened);
        }
    }
}
