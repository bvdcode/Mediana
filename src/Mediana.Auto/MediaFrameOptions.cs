// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public record MediaFrameOptions
    {
        public MediaFrameFormat Format { get; init; }
        public int MaximumWidth { get; init; } = int.MaxValue;
        public int MaximumHeight { get; init; } = int.MaxValue;
        public int? StreamIndex { get; init; }
        public int PageIndex { get; init; }
        /// <summary>JPEG or lossy WebP quality. Omit for lossless WebP.</summary>
        public int? Quality { get; init; }
        public Action<string>? WarningHandler { get; init; }
    }
}
