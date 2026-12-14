// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    internal record HevcAccessUnit(HevcConfiguration Configuration, IReadOnlyList<HevcSliceHeader> Slices,
        bool EndSequence, bool EndStream, bool ContainsOtherLayerPicture)
    {
        public bool IsRandomAccess()
        {
            if (Slices.Count == 0 || Slices[0].NalType is < 16 or > 21) { return false; }
            HevcSliceHeaders.Partition(Slices);
            return true;
        }
    }
}
