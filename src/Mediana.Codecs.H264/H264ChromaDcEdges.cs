// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264ChromaDcEdges(int Position, int Pitch, bool TopLeft, bool TopRight, int LeftMask)
    {
        internal static H264ChromaDcEdges Mapped(H264Picture picture, int plane, int x, int y, int height, bool constrained)
        {
            H264MappedIntraEdges edges = new(picture, plane, x, y, constrained);
            int mask = 0;
            for (int row = 0; row < height; row += 4)
            {
                if (edges.CanRead(-1, row, 4))
                {
                    mask |= 1 << (row / 4);
                }
            }
            return new(edges.Position, edges.Pitch, edges.CanRead(0, -1, 4), edges.CanRead(4, -1, 4), mask);
        }

        internal void Write<TSample>(ReadOnlySpan<TSample> pixels, Span<TSample> destination, int stride, int height,
            ReadOnlySpan<int> dc, int maximum) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int top = Position - Pitch;
            int? aboveLeft = TopLeft ? H264IntraPrediction<TSample>.SumFour(pixels[top..]) : null;
            int? aboveRight = TopRight ? H264IntraPrediction<TSample>.SumFour(pixels[(top + 4)..]) : null;
            for (int row = 0; row < height; row += 4)
            {
                int? beside = (LeftMask & (1 << (row / 4))) != 0
                    ? H264IntraPrediction<TSample>.SumFour(pixels[(Position + row * Pitch - 1)..], Pitch) : null;
                (int first, int second) = H264IntraPrediction<TSample>.ChromaDcBand(aboveLeft, aboveRight, beside, row == 0, maximum);
                if (!dc.IsEmpty)
                {
                    first = Math.Clamp(first + H264ChromaDcReconstruction.Round(dc[row / 2]), 0, maximum);
                    second = Math.Clamp(second + H264ChromaDcReconstruction.Round(dc[row / 2 + 1]), 0, maximum);
                }
                H264IntraPrediction<TSample>.WriteChromaDcBand(destination[(row * stride)..], first, second, stride);
            }
        }
    }
}
