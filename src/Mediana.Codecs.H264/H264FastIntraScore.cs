// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264FastIntraScore(int Mode, int ChromaMode, int Luma, int Chroma)
    {
        public int Difference => Luma + Chroma;
    }
}
