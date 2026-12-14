// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;

namespace Mediana.Codecs.Lagarith
{
    internal static class LagarithPlanePrediction
    {
        internal static void Restore(Span<byte> samples, int width, bool bottomUp, LagarithFrameType type, bool isLuma,
            CancellationToken cancellationToken)
        {
            int height = samples.Length / width;
            bool wrappedGradient = type == LagarithFrameType.Yuy2;
            Span<byte> first = Row(samples, 0, width, height, bottomUp);
            int left = wrappedGradient && isLuma && width > 1 ? AddLeft(first[1..], 0) : AddLeft(first, 0);
            int diagonal = type == LagarithFrameType.Yv12 ? first[0] : left;
            for (int row = 1; row < height; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> above = Row(samples, row - 1, width, height, bottomUp);
                Span<byte> current = Row(samples, row, width, height, bottomUp);
                int start = 0;
                if (wrappedGradient && row == 1)
                {
                    start = Math.Min(width, isLuma ? 4 : 2);
                    left = AddLeft(current[..start], left);
                    diagonal = above[start - 1];
                }
                if (wrappedGradient)
                {
                    AddMedianWrapped(current, above, start, ref left, ref diagonal);
                }
                else
                {
                    AddMedian(current, above, ref left, ref diagonal);
                }
            }
        }

        private static int AddLeft(Span<byte> line, int previous)
        {
            for (int x = 0; x < line.Length; x++)
            {
                previous = line[x] = (byte)(previous + line[x]);
            }
            return previous;
        }

        private static void AddMedian(Span<byte> current, ReadOnlySpan<byte> above, ref int left, ref int diagonal)
        {
            int previous = left;
            int topLeft = diagonal;
            for (int x = 0; x < current.Length; x++)
            {
                int top = above[x];
                int prediction = ByteMedianPredictor.Select(previous, top, previous + top - topLeft);
                previous = current[x] = (byte)(prediction + current[x]);
                topLeft = top;
            }
            left = previous;
            diagonal = topLeft;
        }

        private static void AddMedianWrapped(Span<byte> current, ReadOnlySpan<byte> above, int start, ref int left, ref int diagonal)
        {
            int previous = left;
            int topLeft = diagonal;
            for (int x = start; x < current.Length; x++)
            {
                int top = above[x];
                int gradient = (byte)(previous + top - topLeft);
                int prediction = ByteMedianPredictor.Select(previous, top, gradient);
                previous = current[x] = (byte)(prediction + current[x]);
                topLeft = top;
            }
            left = previous;
            diagonal = topLeft;
        }

        private static Span<byte> Row(Span<byte> plane, int row, int width, int height, bool bottomUp) =>
            plane.Slice((bottomUp ? height - 1 - row : row) * width, width);
    }
}
