// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Av1
{
    internal static class Av1EncoderMotionSearch
    {
        private const int BlockSide = 8;
        private const int VectorUnit = 8;
        private const int SearchRadius = 16;
        internal const int NearestMode = 13;
        internal const int GlobalMode = 15;
        internal const int NewMode = 16;

        internal static Av1MotionBlock Select(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry,
            int x, int y, Av1MotionCandidate nearest, int quantizerStep, int intraCost)
        {
            int predictionX = nearest.Column / VectorUnit;
            int predictionY = nearest.Row / VectorUnit;
            int lambda = Math.Max(1, quantizerStep / 8);
            int bestX = 0;
            int bestY = 0;
            int bestCost = Sad(block, reference, geometry, x, y) + lambda;
            if (predictionX != 0 || predictionY != 0)
            {
                int nearestCost = Sad(block, reference, geometry, x + predictionX, y + predictionY) + lambda * 2;
                if (nearestCost < bestCost)
                {
                    bestX = predictionX;
                    bestY = predictionY;
                    bestCost = nearestCost;
                }
            }
            if (bestCost > lambda * 2)
            {
                int minX = Math.Max(-SearchRadius, -x);
                int maxX = Math.Min(SearchRadius, geometry.Width - BlockSide - x);
                int minY = Math.Max(-SearchRadius, -y);
                int maxY = Math.Min(SearchRadius, geometry.Height - BlockSide - y);
                ReadOnlySpan<int> directions = [-1, 0, 1, 0, -1];
                for (int step = SearchRadius / 2; step >= 1; step >>= 1)
                {
                    int centerX = bestX;
                    int centerY = bestY;
                    for (int direction = 0; direction < 4; direction++)
                    {
                        int dx = centerX + directions[direction] * step;
                        int dy = centerY + directions[direction + 1] * step;
                        if (dx < minX || dx > maxX || dy < minY || dy > maxY) { continue; }
                        int cost = Sad(block, reference, geometry, x + dx, y + dy) +
                            lambda * (4 + MagnitudeBits(dx - predictionX) + MagnitudeBits(dy - predictionY));
                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            bestX = dx;
                            bestY = dy;
                        }
                    }
                }
            }
            if (bestCost > intraCost + lambda * 2)
            {
                return new() { Width = 2, Height = 2 };
            }
            int mode = bestX == 0 && bestY == 0 ? GlobalMode
                : bestX == predictionX && bestY == predictionY ? NearestMode : NewMode;
            return new()
            {
                Reference = 1,
                Width = 2,
                Height = 2,
                Mode = (byte)mode,
                Column = bestX * VectorUnit,
                Row = bestY * VectorUnit
            };
        }

        private static int MagnitudeBits(int value) => BitOperations.Log2((uint)Math.Abs(value) + 1);

        private static int Sad(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry, int x, int y)
        {
            int stride = geometry.Stride;
            if (x >= 0 && x <= geometry.Width - BlockSide && y >= 0 && y <= geometry.Height - BlockSide)
            {
                ReadOnlySpan<byte> input = reference[(stride * y + x)..];
                if (Sse2.IsSupported)
                {
                    ref byte start = ref MemoryMarshal.GetReference(input);
                    ref byte original = ref MemoryMarshal.GetReference(block);
                    Vector128<ulong> sum = Vector128<ulong>.Zero;
                    for (int row = 0; row < BlockSide; row += 2)
                    {
                        ulong first = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, row * stride));
                        ulong second = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref start, (row + 1) * stride));
                        Vector128<byte> inputs = Vector128.Create(first, second).AsByte();
                        Vector128<byte> targets = Vector128.LoadUnsafe(ref original, (nuint)(row * BlockSide));
                        sum += Sse2.SumAbsoluteDifferences(inputs, targets).AsUInt64();
                    }
                    return (int)Vector128.Sum(sum);
                }
                int direct = 0;
                for (int row = 0; row < BlockSide; row++)
                {
                    ReadOnlySpan<byte> samples = input.Slice(row * stride, BlockSide);
                    for (int column = 0; column < BlockSide; column++)
                    {
                        direct += Math.Abs(block[row * BlockSide + column] - samples[column]);
                    }
                }
                return direct;
            }
            int sad = 0;
            for (int row = 0; row < BlockSide; row++)
            {
                int offset = Math.Clamp(y + row, 0, geometry.Height - 1) * stride;
                for (int column = 0; column < BlockSide; column++)
                {
                    int source = reference[offset + Math.Clamp(x + column, 0, geometry.Width - 1)];
                    sad += Math.Abs(block[row * BlockSide + column] - source);
                }
            }
            return sad;
        }
    }
}
