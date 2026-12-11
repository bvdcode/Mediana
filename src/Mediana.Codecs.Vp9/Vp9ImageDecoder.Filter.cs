// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Vp9
{
    internal ref partial struct Vp9ImageDecoder<T> where T : unmanaged, IBinaryInteger<T>
    {
        private const int FilterLevelCount = 64;
        private const int Segments = 8;
        private const int FilterReferences = 4;
        private const int FilterModes = 2;
        private const int FilterGroupLength = 4;
        private const int GroupsPerBlock = 2;
        private const int SuperblockMi = 8;

        internal void Filter()
        {
            if (header.FilterLevel == 0)
            {
                return;
            }

            Span<int> levels = stackalloc int[Segments * FilterReferences * FilterModes];
            FillFilterLevels(levels);
            Span<Vp9LoopFilterThresholds> thresholds = stackalloc Vp9LoopFilterThresholds[FilterLevelCount];
            FillFilterThresholds(thresholds);
            Span<int> chromaTransforms = stackalloc int[Widths.Length];
            if (reconstructChroma)
            {
                for (int size = 0; size < chromaTransforms.Length; size++)
                {
                    chromaTransforms[size] = size < 3 ? 0 : Math.Min(
                        BitOperations.Log2((uint)(Widths[size] >> subX)),
                        BitOperations.Log2((uint)(Heights[size] >> subY))) - 2;
                }
            }

            int frameRows = header.MiRows, frameColumns = header.MiColumns;
            for (int row = 0; row < frameRows; row += SuperblockMi)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int column = 0; column < frameColumns; column += SuperblockMi)
                {
                    FilterPlane(pixels[..yLength], row, column, 0, 0, levels, thresholds, []);
                    if (reconstructChroma)
                    {
                        FilterPlane(pixels.Slice(yLength, uvLength), row, column, subX, subY, levels, thresholds, chromaTransforms);
                        FilterPlane(pixels.Slice(yLength + uvLength, uvLength), row, column, subX, subY, levels, thresholds, chromaTransforms);
                    }
                }
            }
        }

        private void FillFilterLevels(scoped Span<int> levels)
        {
            for (int segment = 0; segment < Segments; segment++)
            {
                int level = header.FilterLevel;
                if (header.Segmentation && state.SegmentEnabled[segment * 4 + 1])
                {
                    int feature = state.SegmentFeatures[segment * 4 + 1];
                    level = Math.Clamp(state.AbsoluteSegments ? feature : level + feature, 0, FilterLevelCount - 1);
                }
                for (int reference = 0; reference < FilterReferences; reference++)
                {
                    for (int mode = 0; mode < FilterModes; mode++)
                    {
                        int delta = reference == 0 ? state.ReferenceDeltas[0] : state.ReferenceDeltas[reference] + state.ModeDeltas[mode];
                        int index = (segment * FilterReferences + reference) * FilterModes + mode;
                        levels[index] = header.FilterDeltas
                            ? Math.Clamp(level + (delta << (header.FilterLevel >> 5)), 0, FilterLevelCount - 1)
                            : level;
                    }
                }
            }
        }

        private void FillFilterThresholds(scoped Span<Vp9LoopFilterThresholds> thresholds)
        {
            int sharpness = header.FilterSharpness;
            int shift = sharpness > 4 ? 2 : sharpness > 0 ? 1 : 0;
            int depth = header.Geometry.BitDepth;
            for (int level = 1; level < thresholds.Length; level++)
            {
                int limit = sharpness > 0 ? Math.Clamp(level >> shift, 1, 9 - sharpness) : level;
                thresholds[level] = new(level, limit, depth);
            }
        }

        private void FilterPlane(Span<T> samples, int row, int column, int sx, int sy,
            scoped ReadOnlySpan<int> levels, scoped ReadOnlySpan<Vp9LoopFilterThresholds> thresholds,
            scoped ReadOnlySpan<int> chromaTransforms)
        {
            FilterEdges(samples, row, column, sx, sy, levels, thresholds, chromaTransforms, vertical: true);
            FilterEdges(samples, row, column, sx, sy, levels, thresholds, chromaTransforms, vertical: false);
        }

        private void FilterEdges(Span<T> samples, int row, int column, int sx, int sy,
            scoped ReadOnlySpan<int> levels, scoped ReadOnlySpan<Vp9LoopFilterThresholds> thresholds,
            scoped ReadOnlySpan<int> chromaTransforms, bool vertical)
        {
            int frameRows = header.MiRows, frameColumns = header.MiColumns;
            int rows = (Math.Min(SuperblockMi, frameRows - row) * GroupsPerBlock) >> sy;
            int columns = (Math.Min(SuperblockMi, frameColumns - column) * GroupsPerBlock) >> sx;
            int planeStride = stride >> sx;
            int sampleOrigin = ((row * 8) >> sy) * planeStride + ((column * 8) >> sx);
            int blockOrigin = row * miStride + column;
            int blockStride = miStride << sy;
            int blockWidth = 1 << sx;
            int across = vertical ? 1 : planeStride;
            int along = vertical ? planeStride : 1;
            int acrossBlock = vertical ? blockWidth : blockStride;
            int alongBlock = vertical ? blockStride : blockWidth;
            int originMi = vertical ? column : row;
            int endMi = vertical ? frameColumns : frameRows;
            int edges = vertical ? columns : rows;
            int groups = vertical ? rows : columns;
            int edgeSubsampling = vertical ? sx : sy;
            ReadOnlySpan<byte> extents = vertical ? Widths : Heights;
            bool oddChromaRight = !vertical && sx != 0 && (frameColumns & 1) != 0;
            bool chroma = !chromaTransforms.IsEmpty;
            for (int edge = originMi == 0 ? 1 : 0; edge < edges; edge++)
            {
                int coordinate = originMi * GroupsPerBlock + (edge << edgeSubsampling);
                bool limitWidth = edgeSubsampling != 0 && coordinate == (endMi - 1) * GroupsPerBlock;
                bool suppressRightmostTransform = oddChromaRight && (edge & 1) != 0;
                int blockIndex = blockOrigin + (edge / GroupsPerBlock) * acrossBlock;
                int offset = sampleOrigin + edge * FilterGroupLength * across;
                for (int group = 0; group < groups; group += GroupsPerBlock, blockIndex += alongBlock)
                {
                    ref readonly Vp9BlockInfo block = ref blocks[blockIndex];
                    int mode = block.Mode is 10 or 11 or 13 ? 1 : 0;
                    int levelIndex = (block.Segment * FilterReferences + block.ReferenceZero) * FilterModes + mode;
                    int level = levels[levelIndex];
                    if (level == 0)
                    {
                        continue;
                    }

                    int transform = chroma ? Math.Min(block.Transform, chromaTransforms[block.Size]) : block.Transform;
                    int size = edgeSubsampling == 0 ? block.Size : Math.Max(6, (int)block.Size);
                    int extent = Math.Max(GroupsPerBlock, extents[size] / FilterGroupLength);
                    bool blockEdge = (coordinate & (extent - 1)) == 0;
                    bool singleGroup = group + 1 == groups;
                    bool transformEdge = (!block.Inter || !block.Skip) && (edge & ((1 << transform) - 1)) == 0 &&
                        !(suppressRightmostTransform && singleGroup);
                    if (!blockEdge && !transformEdge)
                    {
                        continue;
                    }

                    int filterSize = transform == 0 && (edge & 7) == 0 ? 1 : Math.Min(2, transform);
                    if (filterSize == 2 && limitWidth)
                    {
                        filterSize = 1;
                    }
                    int lineCount = FilterGroupLength * (singleGroup ? 1 : GroupsPerBlock);
                    int start = offset + group * FilterGroupLength * along;
                    Vp9LoopFilter.ApplyLines(samples, start, across, along, lineCount, filterSize, thresholds[level]);
                }
            }
        }
    }
}
