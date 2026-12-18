// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public record MediaHlsOptions : MediaRenditionOptions
    {
        /// <summary>Shared limit for the input cache, indexed reader, codecs and segment buffers charged to the media allocator.</summary>
        public long BufferBudgetBytes { get; init; } = long.MaxValue;
        /// <summary>Target progressive 8-bit AVC 4:2:0 up to level 4.1 with mono or stereo AAC-LC.</summary>
        public bool BrowserCompatible { get; init; }
        public TimeSpan SegmentDuration { get; init; } = TimeSpan.FromSeconds(6);
        public TimeSpan? MaximumSegmentDuration { get; init; }
        public long? MaximumSegmentBytes { get; init; }
        /// <summary>Require AAC instead of preserving other MPEG-TS compatible audio.</summary>
        public bool RequireAac { get; init; }
    }
}
