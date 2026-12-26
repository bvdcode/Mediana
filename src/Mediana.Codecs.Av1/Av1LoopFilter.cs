// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal static class Av1LoopFilter
    {
        internal static void Apply<T>(Span<T> pixels, Av1SequenceHeader sequence, Av1LoopFilterParameters parameters,
            ReadOnlySpan<Av1FilterBlock> blocks, CancellationToken cancellationToken, Av1Segmentation segmentation = default,
            int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            if (!parameters.Enabled) { return; }
            if (blocks.Length != sequence.MiColumns * sequence.MiRows || pixels.Length != sequence.SampleCount)
            {
                throw new ArgumentException("The AV1 loop-filter buffers have invalid extents.");
            }
            int coefficientShift = Av1LoopFilterKernel.CoefficientShift<T>(bitDepth);
            int planes = sequence.Monochrome ? 1 : 3;
            for (int plane = 0; plane < planes; plane++)
            {
                if ((plane == 1 && parameters.U == 0) || (plane == 2 && parameters.V == 0)) { continue; }
                int stride = sequence.PlaneStride(plane);
                Span<T> samples = pixels.Slice(sequence.PlaneOffset(plane), stride * sequence.PlaneStorageHeight(plane));
                FilterPass(samples, stride, sequence, parameters, blocks, plane, vertical: true, segmentation,
                    coefficientShift, cancellationToken);
                FilterPass(samples, stride, sequence, parameters, blocks, plane, vertical: false, segmentation,
                    coefficientShift, cancellationToken);
            }
        }

        private static void FilterPass<T>(Span<T> pixels, int stride, Av1SequenceHeader sequence,
            Av1LoopFilterParameters parameters, ReadOnlySpan<Av1FilterBlock> blocks, int plane, bool vertical,
            Av1Segmentation segmentation, int coefficientShift, CancellationToken cancellationToken)
            where T : unmanaged, IBinaryInteger<T>
        {
            int subX = sequence.PlaneShiftX(plane);
            int subY = sequence.PlaneShiftY(plane);
            int width = sequence.PlaneVisibleWidth(plane);
            int height = sequence.PlaneVisibleHeight(plane);
            int miColumns = sequence.MiColumns;
            int blockRowStep = miColumns << subY;
            int blockColumnStep = 1 << subX;
            int previousOffset = vertical ? blockColumnStep : blockRowStep;
            int across = vertical ? 1 : stride;
            int along = vertical ? stride : 1;
            bool chroma = plane != 0;
            int largestFilter = chroma ? 8 : 16;
            int index = Av1LoopFilterParameters.FilterIndex(plane, vertical ? 0 : 1);
            int baseLevel = parameters.BaseLevel(index);
            int shift = parameters.Sharpness switch { > 4 => 2, > 0 => 1, _ => 0 };
            int maxLimit = parameters.Sharpness > 0 ? 9 - parameters.Sharpness : 63;
            int firstX = vertical ? 4 : 0;
            int firstY = vertical ? 0 : 4;
            int blockRow = subY * miColumns + subX + (vertical ? 0 : blockRowStep);
            int subAcross = vertical ? subX : subY;

            for (int y = firstY; y < height; y += 4, blockRow += blockRowStep)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int offset = y * stride;
                int blockIndex = blockRow + (vertical ? blockColumnStep : 0);
                for (int x = firstX; x < width; x += 4, blockIndex += blockColumnStep)
                {
                    Av1FilterBlock current = blocks[blockIndex];
                    Av1TransformSize transform = Av1TransformSize.FromIndex(chroma ? current.ChromaTransform : current.LumaTransform);
                    int transformExtent = vertical ? transform.Width : transform.Height;
                    int coordinate = vertical ? x : y;
                    if (!IsFilterBoundary(current, coordinate, transformExtent, vertical, subAcross)) { continue; }

                    Av1FilterBlock previous = blocks[blockIndex - previousOffset];
                    int level = parameters.LevelForIndex(index, baseLevel, current, segmentation);
                    if (level == 0) { level = parameters.LevelForIndex(index, baseLevel, previous, segmentation); }
                    if (level == 0) { continue; }
                    Av1TransformSize previousTransform = Av1TransformSize.FromIndex(chroma ? previous.ChromaTransform : previous.LumaTransform);
                    int previousExtent = vertical ? previousTransform.Width : previousTransform.Height;
                    int filterSize = Math.Min(largestFilter, Math.Min(transformExtent, previousExtent));
                    int limit = Math.Clamp(level >> shift, 1, maxLimit);
                    int boundaryLimit = 2 * (level + 2) + limit;
                    Av1LoopFilterKernel.ApplyEdge(pixels, offset + x, across, along, filterSize, chroma,
                        limit, boundaryLimit, level >> 4, coefficientShift);
                }
            }
        }

        private static bool IsFilterBoundary(Av1FilterBlock current, int coordinate, int transformExtent,
            bool vertical, int subAcross)
        {
            if ((coordinate & (transformExtent - 1)) != 0)
            {
                return false;
            }
            if (!current.Skip || current.Reference == 0)
            {
                return true;
            }
            int blockExtent = Math.Max(4, ((vertical ? current.Width4 : current.Height4) * 4) >> subAcross);
            return (coordinate & (blockExtent - 1)) == 0;
        }
    }
}
