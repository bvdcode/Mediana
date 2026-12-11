// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1InterBlockDecision(Av1MotionBlock Motion, Av1MotionCandidate Predictor,
        int NewContext, int ZeroContext, int ReferenceContext, int DrlContext)
    {
        internal bool IsInter => Motion.Reference != 0;
    }
}
