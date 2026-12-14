// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.UtVideo
{
    internal enum UtVideoPrediction : uint
    {
        None = 0,
        Left = 1,
        Gradient = 2,
        Median = 3,
    }
}
