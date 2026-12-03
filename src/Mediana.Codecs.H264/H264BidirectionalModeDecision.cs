// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264BidirectionalModeDecision(
        (int X, int Y) Past, (int X, int Y) Future, H264ReferenceList? SingleList, (int X, int Y) Difference)
    {
        internal ReadOnlySpan<byte> SelectPrediction(ReadOnlySpan<byte> past, ReadOnlySpan<byte> future,
            ReadOnlySpan<byte> direct) => SingleList switch
            {
                null => direct,
                H264ReferenceList.L0 => past,
                H264ReferenceList.L1 => future,
                _ => throw new InvalidOperationException("Invalid H.264 B-picture prediction list.")
            };
    }
}
