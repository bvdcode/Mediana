// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal record H264ColourPlaneSlices(IReadOnlyList<H264SliceRegion> Cb, IReadOnlyList<H264SliceRegion> Cr);
}
