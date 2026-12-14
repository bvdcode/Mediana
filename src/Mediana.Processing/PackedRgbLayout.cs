// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Processing
{
    /// <summary>Byte order in a packed RGB row. A stores straight alpha. X preserves the destination byte.</summary>
    public enum PackedRgbLayout
    {
        Rgb24,
        Bgr24,
        Rgba32,
        Bgra32,
        Argb32,
        Abgr32,
        Rgbx32,
        Bgrx32,
        Xrgb32,
        Xbgr32
    }
}
