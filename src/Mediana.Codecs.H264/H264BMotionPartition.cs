// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264BMotionPartition(H264BPredictionMode Mode, H264MotionRegion Area,
        int First, int Count);
}
