// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G726
{
    internal readonly record struct G726Level(int LogDifference, int ScaleUpdate, int SpeedUpdate);
}
