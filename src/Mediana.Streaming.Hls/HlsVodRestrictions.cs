// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal static class HlsVodRestrictions
    {
        internal static string? FindViolation(HlsVodPlan plan, HlsVodOptions options, bool inspectSize = false)
        {
            if (options.MaximumSegmentDuration is null && options.Transport.MaximumOutputBytes is null) { return null; }
            foreach (HlsVodSegment segment in plan.Segments)
            {
                if (ExceedsMaximumDuration(segment, options.MaximumSegmentDuration))
                {
                    return $"Segment {segment.Number} exceeds the maximum segment duration.";
                }
                if (ExceedsMaximumBytes(plan, segment, options, inspectSize))
                {
                    return $"Stream copy cannot guarantee the MPEG-TS byte limit for segment {segment.Number}.";
                }
            }
            return null;
        }

        private static bool ExceedsMaximumDuration(HlsVodSegment segment, MediaDuration? maximum)
        {
            if (maximum is not MediaDuration limit)
            {
                return false;
            }
            MediaTimestamp boundary = new(limit.Value, limit.TimeBase);
            MediaTimestamp segmentDuration = new(segment.Duration.Value, segment.Duration.TimeBase);
            MediaTimestamp videoDuration = new(segment.Video.Duration.Value, segment.Video.Duration.TimeBase);
            return segmentDuration.CompareTo(boundary) > 0 || videoDuration.CompareTo(boundary) > 0;
        }

        private static bool ExceedsMaximumBytes(HlsVodPlan plan, HlsVodSegment segment, HlsVodOptions options,
            bool inspectSize)
        {
            return !inspectSize && plan.CopiesVideo && options.Transport.MaximumOutputBytes is long bytes &&
                !segment.Size.GuaranteesFit(bytes);
        }
    }
}
