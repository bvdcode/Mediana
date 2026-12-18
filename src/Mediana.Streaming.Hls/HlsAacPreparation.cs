// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;

namespace Mediana.Streaming.Hls
{
    /// <summary>Prepare AAC from a registered decoder. Automatic mode retains compatible AAC.
    /// Gap filling applies to encoded audio. Select Encode to process an existing AAC track.</summary>
    public record HlsAacPreparation(MediaEngine Engine)
    {
        public AacEncoderOptions Encoder { get; init; } = new();
        public int? Channels { get; init; }
        /// <summary>Allow compatible non-AAC packets when the rendition does not require AAC.</summary>
        public bool PreserveCompatibleAudio { get; init; }
        public bool FillGapsWithSilence { get; init; } = true;
    }
}
