// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal readonly record struct Mp4ClassicSample(long Offset, int Bytes, uint Duration, int CompositionOffset, bool Sync);
}
