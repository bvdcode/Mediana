// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Lagarith
{
    internal enum LagarithFrameType : byte
    {
        UnalignedRgb = 2,
        Yuy2 = 3,
        Rgb = 4,
        Gray = 5,
        SolidRgb = 6,
        Rgba = 8,
        SolidRgba = 9,
        Yv12 = 10,
    }
}
