// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264CabacPairContext(bool InferredField, int FieldContext,
        int UpperLeft, int UpperTop, int LowerLeft, int LowerTop)
    {
        internal int UpperSkip(H264CabacMacroblockState state) =>
            state.SkipCondition(UpperLeft) + state.SkipCondition(UpperTop);

        internal int LowerSkip(H264CabacMacroblockState state) =>
            state.SkipCondition(LowerLeft) + state.SkipCondition(LowerTop);
    }
}
