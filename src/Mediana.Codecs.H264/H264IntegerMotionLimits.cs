// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264IntegerMotionLimits(int MaximumDifference, int MaximumVariance)
    {
        public static H264IntegerMotionLimits FastCabac => new(H264SourceMacroblock.ByteCount * 3 / 2, 4);
        public static H264IntegerMotionLimits Cavlc => new(H264SourceMacroblock.ByteCount, 2);
    }
}
