// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1EncoderMotionPredictors(Av1MotionCandidate Nearest, Av1MotionCandidate Near)
    {
        internal bool HasDistinctNear => (Near.Row | Near.Column) != 0 &&
            (Near.Row != Nearest.Row || Near.Column != Nearest.Column);
    }
}
