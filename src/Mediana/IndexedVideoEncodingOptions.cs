// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana
{
    internal record IndexedVideoEncodingOptions(VideoFormat OutputFormat, int MaximumGroups);
}
