// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal ref struct H264FastIntraProbe(Span<byte> prediction)
    {
        public readonly Span<byte> Prediction = prediction;
        public H264FastIntraScore? Score;
        public H264FastIntraLumaScore? LumaScore;
        public bool Selected;
    }
}
