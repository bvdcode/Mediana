// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public record MediaHlsOptions : MediaRenditionOptions
    {
        public TimeSpan SegmentDuration { get; init; } = TimeSpan.FromSeconds(6);
        public TimeSpan? MaximumSegmentDuration { get; init; }
        public long? MaximumSegmentBytes { get; init; }
        /// <summary>Require AAC for audio playback. Disable to retain other MPEG-TS compatible audio.</summary>
        public bool RequireAac { get; init; } = true;
    }
}
