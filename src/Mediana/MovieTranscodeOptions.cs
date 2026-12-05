// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public record MovieTranscodeOptions : VideoTranscodeOptions
    {
        /// <summary>Explicit mono or stereo mix for every selected audio track. Null preserves the input layout.</summary>
        public int? AudioChannels { get; init; }
        /// <summary>Permits a stereo mix for tracks with more than two channels when no explicit mix was requested.</summary>
        public bool DownmixSurroundToStereo { get; init; }
    }
}
