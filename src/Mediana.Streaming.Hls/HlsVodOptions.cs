// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.MpegTs;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>One MPEG-TS rendition. Select a video track and optionally one audio track.
    /// Automatic mode prefers compatible compressed packets. Supply encoding settings for tracks that may need conversion.</summary>
    public record HlsVodOptions
    {
        public HlsPlanningOptions Planning { get; init; } = new();
        /// <summary>Hard duration limit, including a copied audio tail. May require a shorter interval or video encoding.</summary>
        public MediaDuration? MaximumSegmentDuration { get; init; }
        /// <summary>MaximumOutputBytes applies independently to every segment. Copy requires a proven fit.</summary>
        public MpegTsWriteOptions Transport { get; init; } = new();
        public int VideoStreamIndex { get; init; }
        public int? AudioStreamIndex { get; init; }
        public HlsTrackMode VideoMode { get; init; }
        public HlsTrackMode AudioMode { get; init; }
        public bool RequireAac { get; init; }
        public HlsAvcEncoding? VideoEncoding { get; init; }
        public HlsAacEncoding? AudioEncoding { get; init; }
        public MediaOpenOptions Input { get; init; } = new();
    }
}
