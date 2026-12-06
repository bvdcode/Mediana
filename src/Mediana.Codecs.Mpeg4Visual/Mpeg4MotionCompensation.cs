// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.Mpeg4Visual
{
    internal static class Mpeg4MotionCompensation
    {
        internal static void PredictHalf(Span<byte> target, ReadOnlySpan<byte> reference, int width, int height,
            int x, int y, int blockWidth, int blockHeight, int mx, int my, bool rounding, bool average)
        {
            int dx = mx >> 1, dy = my >> 1, fx = mx & 1, fy = my & 1, round = rounding ? 0 : 1;
            bool interior = x + dx >= 0 && y + dy >= 0 && x + dx + blockWidth + fx <= width && y + dy + blockHeight + fy <= height;
            if (interior)
            {
                HalfSampleMotionCompensation.Predict(target[(y * width + x)..],
                    reference[((y + dy) * width + x + dx)..], width, blockWidth, blockHeight, fx, fy, round, average);
                return;
            }
            for (int row = 0; row < blockHeight; row++)
            {
                int ry = Math.Clamp(y + dy + row, 0, height - 1), ry1 = Math.Clamp(y + dy + row + fy, 0, height - 1);
                for (int column = 0; column < blockWidth; column++)
                {
                    int rx = Math.Clamp(x + dx + column, 0, width - 1), rx1 = Math.Clamp(x + dx + column + fx, 0, width - 1);
                    int value;
                    if (fx == 0 && fy == 0) { value = reference[ry * width + rx]; }
                    else if (fy == 0) { value = (reference[ry * width + rx] + reference[ry * width + rx1] + round) >> 1; }
                    else if (fx == 0) { value = (reference[ry * width + rx] + reference[ry1 * width + rx] + round) >> 1; }
                    else { value = (reference[ry * width + rx] + reference[ry * width + rx1] + reference[ry1 * width + rx] + reference[ry1 * width + rx1] + round + 1) >> 2; }
                    int at = (y + row) * width + x + column;
                    target[at] = (byte)(average ? (target[at] + value + 1) >> 1 : value);
                }
            }
        }
    }
}
