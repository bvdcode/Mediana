// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Av1
{
    internal static class Av1WarpPrediction
    {
        private const int BlockSize = 8;
        private const int TapCount = 8;
        private const int FilterExtent = BlockSize + TapCount - 1;
        private const int PhaseBits = 10;
        private const int PhaseCenter = (64 << PhaseBits) + (1 << (PhaseBits - 1));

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
            int visibleWidth = source.PlaneVisibleWidth(plane);
            int lastY = source.PlaneVisibleHeight(plane) - 1;
            int sourceStride = source.PlaneStride(plane);
            ReadOnlySpan<T> pixels = MemoryMarshal.Cast<byte, T>(reference.Pixels.Memory.Span)[source.PlaneOffset(plane)..];
            Span<short> intermediate = stackalloc short[BlockSize * FilterExtent];
            Span<T> edge = stackalloc T[FilterExtent];
            for (int blockY = 0; blockY < height; blockY += BlockSize)
            {
                int blockHeight = Math.Min(BlockSize, height - blockY);
                for (int blockX = 0; blockX < width; blockX += BlockSize)
                {
                    int blockWidth = Math.Min(BlockSize, width - blockX);
                    int srcX = (x + blockX + 4) << subX;
                    int srcY = (y + blockY + 4) << subY;
                    long positionX = ((long)warp.A * srcX + (long)warp.B * srcY + warp.X) >> subX;
                    long positionY = ((long)warp.C * srcX + (long)warp.D * srcY + warp.Y) >> subY;
                    int firstX = (int)(positionX >> 16) - 7;
                    int firstY = (int)(positionY >> 16) - 7;
                    int horizontalPhase = ((int)positionX & 65472) - 4 * warp.Alpha - 7 * warp.Beta + PhaseCenter;
                    int horizontalRounding = 1 << (precision.HorizontalShift - 1);
                    Span<T> window = edge[..(blockWidth + TapCount - 1)];
                    for (int row = 0; row < blockHeight + TapCount - 1; row++, horizontalPhase += warp.Beta)
                    {
                        int sourceOffset = Math.Clamp(firstY + row, 0, lastY) * sourceStride;
                        ReadOnlySpan<T> samples = HorizontalWindow(pixels.Slice(sourceOffset, visibleWidth), firstX, window);
                        int phase = horizontalPhase;
                        for (int column = 0; column < blockWidth; column++, phase += warp.Alpha)
                        {
                            int sum = Filter(samples.Slice(column, TapCount), phase);
                            // Positive taps sum to at most 175. A 12-bit sample uses a five-bit horizontal shift.
                            intermediate[column * FilterExtent + row] = (short)((sum + horizontalRounding) >> precision.HorizontalShift);
                        }
                    }
                    int verticalPhase = ((int)positionY & 65472) - 4 * warp.Gamma - 4 * warp.Delta + PhaseCenter;
                    int verticalRounding = 1 << (precision.VerticalShift - 1);
                    for (int row = 0; row < blockHeight; row++, verticalPhase += warp.Delta)
                    {
                        Span<T> line = destination.Row(x + blockX, y + blockY + row, blockWidth);
                        int phase = verticalPhase;
                        for (int column = 0; column < blockWidth; column++, phase += warp.Gamma)
                        {
                            int sum = Filter<short>(intermediate.Slice(column * FilterExtent + row, TapCount), phase);
                            if (!blend.Active)
                            {
                                line[column] = T.CreateTruncating(Math.Clamp((sum + verticalRounding) >> precision.VerticalShift, 0, precision.Maximum));
                            }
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

        private static ReadOnlySpan<T> HorizontalWindow<T>(ReadOnlySpan<T> source, int start, Span<T> edge)
        {
            if (start >= 0 && start <= source.Length - edge.Length)
            {
                return source.Slice(start, edge.Length);
            }
            int left = Math.Clamp(-start, 0, edge.Length);
            int sourceStart = Math.Clamp(start, 0, source.Length);
            int count = Math.Min(edge.Length - left, source.Length - sourceStart);
            edge[..left].Fill(source[0]);
            source.Slice(sourceStart, count).CopyTo(edge[left..]);
            edge[(left + count)..].Fill(source[^1]);
            return edge;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Filter<T>(ReadOnlySpan<T> samples, int phase) where T : unmanaged, IBinaryInteger<T>
        {
            ReadOnlySpan<short> taps = Av1WarpTables.Filters.Slice((phase >> PhaseBits) * TapCount, TapCount);
            if (Vector128.IsHardwareAccelerated)
            {
                ref T first = ref MemoryMarshal.GetReference(samples);
                Vector128<short> values = typeof(T) == typeof(byte)
                    ? Vector128.WidenLower(Vector64.LoadUnsafe(ref Unsafe.As<T, byte>(ref first)).ToVector128()).AsInt16()
                    : Vector128.LoadUnsafe(ref Unsafe.As<T, short>(ref first));
                Vector128<short> coefficients = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(taps));
                return Sse2.IsSupported
                    ? Vector128.Sum(Sse2.MultiplyAddAdjacent(values, coefficients))
                    : Vector128.Sum(Vector128.WidenLower(values) * Vector128.WidenLower(coefficients) +
                        Vector128.WidenUpper(values) * Vector128.WidenUpper(coefficients));
            }
            int sum = 0;
            for (int tap = 0; tap < TapCount; tap++)
            {
                sum += taps[tap] * int.CreateTruncating(samples[tap]);
            }
            return sum;
        }
    }
}
