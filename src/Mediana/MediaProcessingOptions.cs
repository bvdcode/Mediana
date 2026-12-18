// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    public record MediaProcessingOptions
    {
        /// <summary>Optional half-open interval on the input reader's presentation timeline.
        /// Original timestamps are preserved. Container-declared presentation selections also apply to encoded tracks.</summary>
        public MediaTimeRange? Selection { get; init; }
        /// <summary>Apply container-declared edits to copied tracks and present the start of a selection at zero.
        /// Requires an output writer supporting presentation edits. Packet timestamps remain unchanged.</summary>
        public bool ApplyPresentationEdits { get; init; }
        /// <summary>Retain a video decoder and its boundary frame between adjacent complete-frame
        /// intervals on the same indexed container. A false value also releases previously retained state.</summary>
        public bool ReuseVideoDecoder { get; init; } = true;
        public MediaOpenOptions Input { get; init; } = new();
    }
}
