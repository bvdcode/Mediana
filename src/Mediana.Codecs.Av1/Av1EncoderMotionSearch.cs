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
        private const int HalfSample = VectorUnit / 2;
        private const int QuarterSample = VectorUnit / 4;
        private const int SearchRadius = 16;
        internal const int NearestMode = 13;
        internal const int NearMode = 14;
        internal const int GlobalMode = 15;
        internal const int NewMode = 16;

        internal static Av1MotionBlock Select(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry,
            int x, int y, Av1EncoderMotionPredictors predictors, int quantizerStep, int intraCost, Span<byte> prediction)
        {
            Av1MotionCandidate nearest = predictors.Nearest;
            int predictionX = nearest.Column / VectorUnit;
            int predictionY = nearest.Row / VectorUnit;
            int lambda = Math.Max(1, quantizerStep / 8);
            int bestX = 0;
            int bestY = 0;
            int bestCost = Sad(block, reference, geometry, x, y) + lambda;
            if (predictionX != 0 || predictionY != 0)
            {
                int nearestCost = Sad(block, reference, geometry, x + predictionX, y + predictionY) +
                    VectorCost(predictionX * VectorUnit, predictionY * VectorUnit, predictors, lambda);
                if (nearestCost < bestCost)
                {
                    bestX = predictionX;
                    bestY = predictionY;
                    bestCost = nearestCost;
                }
            }
            Av1MotionCandidate near = predictors.Near;
            if (predictors.HasDistinctNear && !HasFraction(near.Column, near.Row) && bestCost > lambda * 3)
            {
                int nearX = near.Column / VectorUnit;
                int nearY = near.Row / VectorUnit;
                int nearCost = Sad(block, reference, geometry, x + nearX, y + nearY) + lambda * 3;
                if (nearCost < bestCost)
                {
                    bestX = nearX;
                    bestY = nearY;
                    bestCost = nearCost;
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
                            VectorCost(dx * VectorUnit, dy * VectorUnit, predictors, lambda);
                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            bestX = dx;
                            bestY = dy;
                        }
                    }
                }
            }
            int column = bestX * VectorUnit;
            int row = bestY * VectorUnit;
            Span<byte> fractionalPrediction = stackalloc byte[BlockSide * BlockSide];
            if (bestCost > lambda * 3)
            {
                Refine(block, reference, geometry, x, y, predictors, lambda, fractionalPrediction, ref column, ref row, ref bestCost);
            }
            if (bestCost > intraCost + lambda * 2)
            {
                return new() { Width = 2, Height = 2 };
            }
            Av1MotionBlock motion = CreateMotion(column, row, predictors);
            if (HasFraction(column, row))
            {
                fractionalPrediction.CopyTo(prediction);
            }
            else
            {
                Av1MotionCompensation.PredictUnscaled(prediction, geometry, reference, 0, x, y, BlockSide, BlockSide, motion);
            }
            return motion;
        }

        private static void Refine(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry,
            int x, int y, Av1EncoderMotionPredictors predictors, int lambda, Span<byte> prediction, ref int column, ref int row, ref int bestCost)
        {
            int candidateColumn = column;
            int candidateRow = row;
            int proxy = bestCost;
            ReadOnlySpan<int> directions = [-1, 0, 1, 0, -1];
            for (int step = HalfSample; step >= QuarterSample; step >>= 1)
            {
                int centerColumn = candidateColumn;
                int centerRow = candidateRow;
                for (int direction = 0; direction < 4; direction++)
                {
                    int dx = centerColumn + directions[direction] * step;
                    int dy = centerRow + directions[direction + 1] * step;
                    int cost = Av1EncoderBilinearSad.Measure(block, reference, geometry, x, y, dx, dy) +
                        VectorCost(dx, dy, predictors, lambda);
                    if (cost < proxy)
                    {
                        candidateColumn = dx;
                        candidateRow = dy;
                        proxy = cost;
                    }
                }
            }

            Span<byte> filtered = stackalloc byte[BlockSide * BlockSide];
            if (candidateColumn != column || candidateRow != row)
            {
                int cost = FractionalCost(block, reference, geometry, x, y, candidateColumn, candidateRow, predictors, lambda, filtered);
                if (cost < bestCost)
                {
                    column = candidateColumn;
                    row = candidateRow;
                    bestCost = cost;
                    filtered.CopyTo(prediction);
                }
            }
            Av1MotionCandidate nearest = predictors.Nearest;
            CheckFractional(nearest, candidateColumn, candidateRow, block, reference, geometry, x, y, predictors, lambda,
                filtered, prediction, ref column, ref row, ref bestCost);
            if (predictors.HasDistinctNear)
            {
                CheckFractional(predictors.Near, candidateColumn, candidateRow, block, reference, geometry, x, y, predictors, lambda,
                    filtered, prediction, ref column, ref row, ref bestCost);
            }
        }

        private static void CheckFractional(Av1MotionCandidate candidate, int checkedColumn, int checkedRow,
            ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry, int x, int y,
            Av1EncoderMotionPredictors predictors, int lambda, Span<byte> filtered, Span<byte> prediction,
            ref int column, ref int row, ref int bestCost)
        {
            if (!HasFraction(candidate.Column, candidate.Row) || (candidate.Column == checkedColumn && candidate.Row == checkedRow))
            {
                return;
            }
            int cost = FractionalCost(block, reference, geometry, x, y, candidate.Column, candidate.Row, predictors, lambda, filtered);
            if (cost < bestCost)
            {
                column = candidate.Column;
                row = candidate.Row;
                bestCost = cost;
                filtered.CopyTo(prediction);
            }
        }

        private static int FractionalCost(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry,
            int x, int y, int column, int row, Av1EncoderMotionPredictors predictors, int lambda, Span<byte> prediction)
        {
            Av1MotionCompensation.PredictUnscaled(prediction, geometry, reference, 0, x, y, BlockSide, BlockSide,
                CreateMotion(column, row, predictors));
            return InteriorSad(block, prediction, BlockSide) + VectorCost(column, row, predictors, lambda);
        }

        private static bool HasFraction(int column, int row) => ((column | row) & (VectorUnit - 1)) != 0;

        private static Av1MotionBlock CreateMotion(int column, int row, Av1EncoderMotionPredictors predictors)
        {
            return new Av1MotionBlock
            {
                Reference = 1,
                Width = 2,
                Height = 2,
                Mode = (byte)MotionMode(column, row, predictors),
                Column = column,
                Row = row
            };
        }

        private static int MotionMode(int column, int row, Av1EncoderMotionPredictors predictors)
        {
            if ((column | row) == 0) { return GlobalMode; }
            if (column == predictors.Nearest.Column && row == predictors.Nearest.Row) { return NearestMode; }
            return column == predictors.Near.Column && row == predictors.Near.Row ? NearMode : NewMode;
        }

        private static int VectorCost(int column, int row, Av1EncoderMotionPredictors predictors, int lambda)
            => lambda * (MotionMode(column, row, predictors) switch
            {
                GlobalMode => 1,
                NearestMode => 2,
                NearMode => 3,
                NewMode => 4 + MagnitudeBits(column - predictors.Nearest.Column) + MagnitudeBits(row - predictors.Nearest.Row),
                _ => throw new InvalidOperationException("The AV1 encoder motion mode is invalid.")
            });

        private static int MagnitudeBits(int value) => BitOperations.Log2((uint)(Math.Abs(value) / VectorUnit) + 1);

        private static int Sad(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry, int x, int y)
        {
            int stride = geometry.Stride;
            if (x >= 0 && x <= geometry.Width - BlockSide && y >= 0 && y <= geometry.Height - BlockSide)
            {
                return InteriorSad(block, reference[(stride * y + x)..], stride);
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

        private static int InteriorSad(ReadOnlySpan<byte> block, ReadOnlySpan<byte> source, int stride)
        {
            if (Sse2.IsSupported)
            {
                ref byte start = ref MemoryMarshal.GetReference(source);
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
            int sad = 0;
            for (int row = 0; row < BlockSide; row++)
            {
                ReadOnlySpan<byte> samples = source.Slice(row * stride, BlockSide);
                for (int column = 0; column < BlockSide; column++)
                {
                    sad += Math.Abs(block[row * BlockSide + column] - samples[column]);
                }
            }
            return sad;
        }
    }
}
