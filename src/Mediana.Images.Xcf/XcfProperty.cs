// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Images.Xcf
{
    internal enum XcfProperty : uint
    {
        ColorMap = 1,
        Opacity = 6,
        LayerMode = 7,
        Visible = 8,
        ApplyMask = 11,
        ShowMask = 13,
        Offsets = 15,
        Compression = 17,
        FloatingSelection = 20,
        Parasites = 21,
        Group = 29,
        ItemPath = 30,
        FloatOpacity = 33,
        CompositeMode = 35,
        CompositeSpace = 36
    }
}
