// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    public record VisualExportResult(long Frames, long BytesWritten, int Width, int Height,
        MediaTimestamp? FirstTimestamp, MediaDuration? ProcessedDuration)
    {
        /// <summary>Original container video track, or null for standalone images, documents or raw pixels.</summary>
        public int? StreamIndex { get; init; }
    }
}
