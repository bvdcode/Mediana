// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vp8
{
    internal readonly record struct Vp8MotionContext(Vp8MotionVector Best, Vp8MotionVector Nearest, Vp8MotionVector Near)
    {
        private static ReadOnlySpan<byte> ModeContexts =>
        [7, 1, 1, 143, 14, 18, 14, 107, 135, 64, 57, 68, 60, 56, 128, 65, 159, 134, 128, 34, 234, 188, 128, 28];

        internal static Vp8MotionContext Create(in Vp8Macroblock left, in Vp8Macroblock above, in Vp8Macroblock aboveLeft,
            int reference, ReadOnlySpan<int> signBias, int column, int row, int columns, int rows, Span<byte> probabilities)
        {
            Span<Vp8MotionVector> candidates = stackalloc Vp8MotionVector[4];
            Span<int> counts = stackalloc int[4];
            candidates.Clear(); counts.Clear(); int cursor = 0;
            Accumulate(above, 2, reference, signBias, candidates, counts, ref cursor);
            Accumulate(left, 2, reference, signBias, candidates, counts, ref cursor);
            Accumulate(aboveLeft, 1, reference, signBias, candidates, counts, ref cursor);
            if (counts[3] != 0 && candidates[3] == candidates[1]) { counts[1]++; }
            counts[3] = (IsSplit(above) + IsSplit(left)) * 2 + IsSplit(aboveLeft);
            if (counts[2] > counts[1]) { (counts[1], counts[2]) = (counts[2], counts[1]); (candidates[1], candidates[2]) = (candidates[2], candidates[1]); }
            Vp8MotionVector best = (counts[1] >= counts[0] ? candidates[1] : default).Clamp(column, row, columns, rows);
            for (int i = 0; i < 4; i++) { probabilities[i] = ModeContexts[counts[i] * 4 + i]; }
            return new(best, candidates[1].Clamp(column, row, columns, rows), candidates[2].Clamp(column, row, columns, rows));
        }

        internal static int IsSplit(in Vp8Macroblock block) => block.Reference != 0 && block.Mode == 4 ? 1 : 0;

        private static void Accumulate(in Vp8Macroblock block, int weight, int reference, ReadOnlySpan<int> biases,
            Span<Vp8MotionVector> candidates, Span<int> counts, ref int cursor)
        {
            if (block.Reference == 0) { return; }
            if (block.Motion == default) { counts[0] += weight; return; }
            Vp8MotionVector motion = biases[block.Reference] == biases[reference] ? block.Motion : block.Motion.Negate();
            if (candidates[cursor] != motion) { candidates[++cursor] = motion; }
            counts[cursor] += weight;
        }
    }
}
