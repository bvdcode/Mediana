// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileEncoder(Av1EncodedBuffer destination, VideoFrame frame,
        Av1SequenceHeader sequence, int quantizerIndex, Span<ushort> cdfs, Span<byte> neighbors, Span<byte> edges,
        ReadOnlySpan<byte> reference, Span<byte> output, Span<Av1MotionBlock> motion)
    {
        private const int SuperblockSide = 16;
        private const int BlockSide = 2;
        private const int PartitionNone = 0;
        private const int PartitionSplit = 3;
        private const int DcMode = 0;
        private readonly Span<ushort> probabilities = cdfs;
        private readonly Span<byte> contexts = neighbors[..CoefficientContextSize(sequence)];
        private readonly Span<byte> codingContexts = neighbors[CoefficientContextSize(sequence)..];
        private readonly Av1ReconstructionEdges reconstruction = new(edges, sequence);
        private readonly ReadOnlySpan<byte> referencePixels = reference;
        private readonly Span<byte> reconstructedPixels = output;
        private readonly Span<Av1MotionBlock> motionBlocks = motion;
        private readonly int dcStep = Av1QuantizerTables.DcForDepth(8)[quantizerIndex];
        private readonly int acStep = Av1QuantizerTables.AcForDepth(8)[quantizerIndex];
        private Av1SymbolWriter symbols = new(destination);

        internal void Encode(CancellationToken cancellationToken)
        {
            Av1TileProbabilities.Initialize(probabilities, quantizerIndex);
            contexts.Clear();
            codingContexts.Clear();
            motionBlocks.Clear();
            for (int row = 0; row < sequence.MiRows; row += SuperblockSide)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int plane = 0; plane < frame.Planes.Count; plane++)
                {
                    Left(plane).Clear();
                }
                for (int column = 0; column < sequence.MiColumns; column += SuperblockSide)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Partition(row, column, SuperblockSide);
                }
            }
            symbols.Finish();
        }

        private void Partition(int row, int column, int side)
        {
            if (row >= sequence.MiRows || column >= sequence.MiColumns)
            {
                return;
            }
            int log = BitOperations.Log2((uint)side);
            if (side == BlockSide)
            {
                symbols.WriteSymbol(Av1PartitionProbabilities.Get(probabilities, log, 0), PartitionNone);
                if (quantizerIndex == 0) { WriteLosslessBlock(row, column); }
                else { WriteQuantizedBlock(row, column); }
                return;
            }

            int half = side >> 1;
            bool hasRows = row + half < sequence.MiRows;
            bool hasColumns = column + half < sequence.MiColumns;
            int context = (row > 0 ? 1 : 0) + (column > 0 ? 2 : 0);
            Span<ushort> cdf = Av1PartitionProbabilities.Get(probabilities, log, context);
            if (hasRows && hasColumns)
            {
                symbols.WriteSymbol(cdf, PartitionSplit);
            }
            else if (hasColumns || hasRows)
            {
                Span<ushort> boundary = stackalloc ushort[3];
                Av1PartitionProbabilities.FillBoundary(cdf, hasColumns, boundary);
                symbols.WriteSymbol(boundary, 1);
            }
            Partition(row, column, half);
            Partition(row, column + half, half);
            Partition(row + half, column, half);
            Partition(row + half, column + half, half);
        }

        private void WriteLosslessBlock(int row, int column)
        {
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.SkipOffset, 3), 0);
            symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.IntraModeOffset, 14), DcMode);
            if (!sequence.Monochrome)
            {
                symbols.WriteSymbol(probabilities.Slice(Av1DefaultCdfs.UvModeCflOffset, 15), DcMode);
            }

            Span<int> coefficients = stackalloc int[16];
            WriteLosslessTransform(0, column, row, coefficients);
            WriteLosslessTransform(0, column + 1, row, coefficients);
            WriteLosslessTransform(0, column, row + 1, coefficients);
            WriteLosslessTransform(0, column + 1, row + 1, coefficients);
            if (!sequence.Monochrome)
            {
                WriteLosslessTransform(1, column >> 1, row >> 1, coefficients);
                WriteLosslessTransform(2, column >> 1, row >> 1, coefficients);
            }
        }

        private void WriteLosslessTransform(int plane, int column, int row, scoped Span<int> coefficients)
        {
            PlaneLayout layout = frame.Planes[plane];
            ReadOnlySpan<byte> samples = frame.Data.Span[layout.Offset..];
            int x = column * 4;
            int y = row * 4;
            int lastColumn = layout.RowBytes - 1;
            int lastRow = layout.Height - 1;
            int prediction = PredictDc(samples, layout.Stride, x, y, lastColumn, lastRow);
            for (int dy = 0; dy < 4; dy++)
            {
                int offset = Math.Min(y + dy, lastRow) * layout.Stride;
                for (int dx = 0; dx < 4; dx++)
                {
                    coefficients[dy * 4 + dx] = samples[offset + Math.Min(x + dx, lastColumn)] - prediction;
                }
            }
            Av1LosslessTransform.Forward(coefficients);

            Span<byte> left = Left(plane);
            ref byte prior = ref left[row & (left.Length - 1)];
            ref byte top = ref Above(plane)[column];
            byte state = WriteCoefficients(plane, coefficients, top, prior, 2);
            top = state;
            prior = state;
        }

        private static int PredictDc(ReadOnlySpan<byte> samples, int stride, int x, int y, int lastColumn, int lastRow)
        {
            int sum = 0;
            int count = 0;
            if (y > 0)
            {
                int offset = Math.Min(y - 1, lastRow) * stride;
                for (int index = 0; index < 4; index++)
                {
                    sum += samples[offset + Math.Min(x + index, lastColumn)];
                }
                count += 4;
            }
            if (x > 0)
            {
                int offset = Math.Min(x - 1, lastColumn);
                for (int index = 0; index < 4; index++)
                {
                    sum += samples[Math.Min(y + index, lastRow) * stride + offset];
                }
                count += 4;
            }
            return count == 0 ? 128 : (sum + count / 2) / count;
        }

        private Span<byte> Above(int plane) => contexts.Slice(ContextOffset(plane), sequence.PlaneColumns(plane));

        private Span<byte> Left(int plane) => contexts.Slice(ContextOffset(plane) + sequence.PlaneColumns(plane),
            SuperblockSide >> sequence.PlaneShiftY(plane));

        private int ContextOffset(int plane)
        {
            return plane == 0 ? 0 : sequence.MiColumns + SuperblockSide + (plane - 1) * (sequence.PlaneColumns(1) + SuperblockSide / 2);
        }

        private static int CoefficientContextSize(Av1SequenceHeader sequence) =>
            (sequence.MiColumns + SuperblockSide) * (sequence.Monochrome ? 1 : 2);

        internal static int ContextSize(Av1SequenceHeader sequence, int quantizerIndex) =>
            CoefficientContextSize(sequence) + (quantizerIndex == 0 ? 0 : (sequence.MiColumns + SuperblockSide) / BlockSide);
    }
}
