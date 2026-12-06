// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Vp9
{
    internal static class Vp9InterPrediction
    {
        internal static int WorkspaceLength(int width, int height, int stepY) => checked(width * ((((height - 1) * stepY + 15) >> 4) + 8));

        internal static void Predict<T>(ReadOnlySpan<T> reference, int referenceStride, int referenceWidth, int referenceHeight,
            Span<T> destination, int destinationStride, int width, int height, int startX, int startY, int stepX, int stepY,
            int filter, int depth, Span<T> workspace, bool compound) where T : unmanaged, IBinaryInteger<T>
        {
            if (stepX <= 0 || stepX > 32 || stepY <= 0 || stepY > 32 || width <= 0 || width > 64 || height <= 0 || height > 64 || filter < 0 || filter > 3)
            { throw new InvalidDataException("Invalid VP9 fractional prediction geometry."); }
            if (stepX == 16 && stepY == 16 && (startX & 15) == 0 && (startY & 15) == 0)
            { Integer(reference, referenceStride, referenceWidth, referenceHeight, destination, destinationStride, width, height, startX >> 4, startY >> 4, compound); return; }
            int maximum = (1 << depth) - 1;
            ReadOnlySpan<short> filters = Vp9Tables.Interpolation.Slice(filter * 128, 128);
            Span<T> blend = compound ? stackalloc T[width] : Span<T>.Empty;
            int sourceY = startY >> 4;
            if (stepY == 16 && (startY & 15) == 0)
            {
                for (int row = 0; row < height; row++)
                {
                    int sourceRow = Math.Clamp(sourceY + row, 0, referenceHeight - 1);
                    ReadOnlySpan<T> source = reference.Slice(sourceRow * referenceStride, referenceWidth);
                    Span<T> output = destination.Slice(row * destinationStride, width);
                    Vp9SubpixelFilter.Horizontal(source, compound ? blend : output, startX, stepX, filters, maximum);
                    if (compound)
                    {
                        Average(blend, output);
                    }
                }
                return;
            }

            int intermediateHeight = (((height - 1) * stepY + 15) >> 4) + 8;
            workspace = workspace[..checked(width * intermediateHeight)];
            for (int row = 0; row < intermediateHeight; row++)
            {
                int sourceRow = Math.Clamp(sourceY + row - 3, 0, referenceHeight - 1);
                ReadOnlySpan<T> source = reference.Slice(sourceRow * referenceStride, referenceWidth);
                Span<T> horizontal = workspace.Slice(row * width, width);
                Vp9SubpixelFilter.Horizontal(source, horizontal, startX, stepX, filters, maximum);
            }
            int position = startY & 15;
            for (int row = 0; row < height; row++)
            {
                Span<T> output = destination.Slice(row * destinationStride, width);
                Vp9SubpixelFilter.Vertical(workspace, compound ? blend : output, position, maximum, filters);
                if (compound)
                {
                    Average(blend, output);
                }
                position += stepY;
            }
        }

        private static void Integer<T>(ReadOnlySpan<T> source, int stride, int sourceWidth, int sourceHeight,
            Span<T> destination, int destinationStride, int width, int height, int x, int y, bool compound) where T : unmanaged, IBinaryInteger<T>
        {
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<T> input = source.Slice(Math.Clamp(y + row, 0, sourceHeight - 1) * stride, sourceWidth);
                Span<T> output = destination.Slice(row * destinationStride, width);
                if (x >= 0 && x <= sourceWidth - width)
                {
                    input = input.Slice(x, width);
                    if (!compound) { input.CopyTo(output); continue; }
                    Average(input, output);
                    continue;
                }
                for (int column = 0; column < width; column++)
                {
                    int value = int.CreateTruncating(input[Math.Clamp(x + column, 0, sourceWidth - 1)]);
                    output[column] = T.CreateTruncating(compound ? (value + int.CreateTruncating(output[column]) + 1) >> 1 : value);
                }
            }
        }

        private static void Average<T>(ReadOnlySpan<T> input, Span<T> output) where T : unmanaged, IBinaryInteger<T>
        {
            int column = 0;
            if (Vector.IsHardwareAccelerated && Vector<T>.IsSupported)
            {
                for (; column <= output.Length - Vector<T>.Count; column += Vector<T>.Count)
                {
                    Vector<T> first = new(input[column..]);
                    Vector<T> second = new(output[column..]);
                    Vector<T> difference = first ^ second;
                    ((first & second) + (difference >> 1) + (difference & Vector<T>.One)).CopyTo(output[column..]);
                }
            }
            for (; column < output.Length; column++)
            {
                int sum = int.CreateTruncating(input[column]) + int.CreateTruncating(output[column]);
                output[column] = T.CreateTruncating((sum + 1) >> 1);
            }
        }
    }
}
