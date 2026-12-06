// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Av1
{
    internal static class Av1WarpPrediction
    {
        internal static void Apply<T>(Span<T> output, Av1SequenceHeader target, Av1StoredPicture reference,
            int plane, int x, int y, int width, int height, Av1WarpParameters warp, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
            => Predict<T>(new(output[target.PlaneOffset(plane)..], target.PlaneStride(plane)), target, reference, plane, x, y, width, height, warp, default, bitDepth);

        internal static void Predict<T>(Av1PredictionDestination<T> destination, Av1SequenceHeader target, Av1StoredPicture reference,
            int plane, int x, int y, int width, int height, Av1WarpParameters warp, Av1CompoundBlend<T> blend, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            Av1InterPrecision<T> precision = new(bitDepth);
            int subX = target.PlaneShiftX(plane);
            int subY = target.PlaneShiftY(plane);
            Av1SequenceHeader source = reference.PixelGeometry;
            int lastX = source.PlaneVisibleWidth(plane) - 1;
            int lastY = source.PlaneVisibleHeight(plane) - 1;
            int sourceStride = source.PlaneStride(plane);
            ReadOnlySpan<T> pixels = MemoryMarshal.Cast<byte, T>(reference.Pixels.Memory.Span)[source.PlaneOffset(plane)..];
            Span<int> intermediate = stackalloc int[15 * 8];
            for (int blockY = 0; blockY < height; blockY += 8)
            {
                for (int blockX = 0; blockX < width; blockX += 8)
                {
                    int srcX = (x + blockX + 4) << subX;
                    int srcY = (y + blockY + 4) << subY;
                    long positionX = ((long)warp.A * srcX + (long)warp.B * srcY + warp.X) >> subX;
                    long positionY = ((long)warp.C * srcX + (long)warp.D * srcY + warp.Y) >> subY;
                    int ix = (int)(positionX >> 16);
                    int iy = (int)(positionY >> 16);
                    int fractionX = (int)positionX & 65472;
                    int fractionY = (int)positionY & 65472;
                    for (int row = -7; row < 8; row++)
                    {
                        int sourceRow = Math.Clamp(iy + row, 0, lastY) * sourceStride;
                        for (int column = -4; column < 4; column++)
                        {
                            int phase = ((fractionX + warp.Alpha * column + warp.Beta * row + 512) >> 10) + 64;
                            ReadOnlySpan<short> filter = Av1WarpTables.Filters.Slice(phase * 8, 8);
                            int sum = 0;
                            for (int tap = 0; tap < 8; tap++)
                            {
                                sum += filter[tap] * int.CreateTruncating(pixels[sourceRow + Math.Clamp(ix + column - 3 + tap, 0, lastX)]);
                            }
                            intermediate[(row + 7) * 8 + column + 4] = (sum + (1 << (precision.HorizontalShift - 1))) >> precision.HorizontalShift;
                        }
                    }
                    for (int row = 0; row < Math.Min(8, height - blockY); row++)
                    {
                        Span<T> line = destination.Row(x + blockX, y + blockY + row, Math.Min(8, width - blockX));
                        for (int column = 0; column < line.Length; column++)
                        {
                            int phase = ((fractionY + warp.Gamma * (column - 4) + warp.Delta * (row - 4) + 512) >> 10) + 64;
                            ReadOnlySpan<short> filter = Av1WarpTables.Filters.Slice(phase * 8, 8);
                            int sum = 0;
                            for (int tap = 0; tap < 8; tap++) { sum += filter[tap] * intermediate[(row + tap) * 8 + column]; }
                            if (!blend.Active) { line[column] = T.CreateTruncating(Math.Clamp((sum + (1 << (precision.VerticalShift - 1))) >> precision.VerticalShift, 0, precision.Maximum)); }
                            else
                            {
                                T color = blend.Apply(blockY + row, blockX + column, width, (sum + 64) >> 7);
                                if (blend.Second) { line[column] = color; }
                            }
                        }
                    }
                }
            }
        }
    }
}
