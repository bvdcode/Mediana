// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1ObuLayer(bool HasExtension, int TemporalId, int SpatialId)
    {
        internal bool IsInOperatingPoint(int idc) =>
            idc == 0 || (idc & (1 << TemporalId)) != 0 && (idc & (1 << (SpatialId + 8))) != 0;

        internal bool IsSelected(int idc) => !HasExtension || IsInOperatingPoint(idc);
    }
}
