// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Timing;

namespace Mediana
{
    /// <summary>Declares the decoded PCM format for silence in a selected interval, including an interval with no frames.</summary>
    public record AudioGapFillOptions(AudioFormat InputFormat)
    {
        /// <summary>Optional bounds of the audible source, intersected with any container presentation edit.</summary>
        public MediaTimeRange? SourcePresentation { get; init; }
    }
}
