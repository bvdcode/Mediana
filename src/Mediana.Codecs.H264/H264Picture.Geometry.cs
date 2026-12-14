// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public bool IsFieldMacroblock(int x, int y) => Layout.MacroblockAdaptiveFrameField
            ? Grid.IsField(Grid.Address(x, y)) : Layout.IsField;

        internal (int Offset, int Stride) SampleLocation(int plane, int x, int y)
        {
            int stride = Stride(plane);
            if (!Layout.MacroblockAdaptiveFrameField)
            {
                return (y * stride + x, stride);
            }
            int horizontalScale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            int address = Grid.Address(x * horizontalScale, y * verticalScale);
            (int row, int step) = Grid.PixelRow(address, y, 16 / verticalScale);
            return (row * stride + x, stride * step);
        }

        public H264NeighbourLocation? Neighbour(int plane, int x, int y, int offsetX, int offsetY)
        {
            int horizontalScale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            int width = 16 / horizontalScale;
            int height = 16 / verticalScale;
            int address = Grid.Address(x * horizontalScale, y * verticalScale);
            return Grid.Neighbour(address, (x & (width - 1)) + offsetX, (y & (height - 1)) + offsetY, width, height, FirstMacroblock, owners: SliceOwners);
        }

        private (int Left, int Top) MappedBlockIndices(int plane, int x, int y)
        {
            // Block metadata uses logical macroblock rows for both frame and field coding.
            // Only a crossing into another macroblock can change the row mapping or slice.
            int left = (x * HorizontalScale(plane) & 15) != 0
                ? BlockIndex(plane, x - 1, y)
                : ExternalBlockIndex(plane, x, y, -1, 0);
            int top = (y * VerticalScale(plane) & 15) != 0
                ? BlockIndex(plane, x, y - 1)
                : ExternalBlockIndex(plane, x, y, 0, -1);
            return (left, top);
        }

        private int ExternalBlockIndex(int plane, int x, int y, int dx, int dy)
        {
            if (Neighbour(plane, x, y, dx, dy) is not H264NeighbourLocation neighbour)
            {
                return -1;
            }
            (int originX, int originY) = Grid.Position(neighbour.Address);
            return BlockIndex(plane, originX / HorizontalScale(plane) + neighbour.X,
                originY / VerticalScale(plane) + neighbour.Y);
        }

        private int MappedNeighbourCount(int plane, int x, int y)
        {
            (int left, int top) = MappedBlockIndices(plane, x, y);
            Span<byte> counts = Counts(plane);
            if (left < 0)
            {
                return top < 0 ? 0 : counts[top];
            }
            return top < 0 ? counts[left] : (counts[left] + counts[top] + 1) >> 1;
        }

        public int MappedCodedBlockContext(int plane, int x, int y, bool intra)
        {
            (int left, int top) = MappedBlockIndices(plane, x, y);
            Span<byte> counts = Counts(plane);
            bool leftCoded = left < 0 ? intra : counts[left] != 0;
            bool topCoded = top < 0 ? intra : counts[top] != 0;
            return (leftCoded ? 1 : 0) | (topCoded ? 2 : 0);
        }

        private (bool HasTop, bool HasLeft, TSample? Corner) ReadMappedNeighbours<TSample>(int plane, int x, int y,
            int width, int height, int topLength, Span<TSample> top, Span<TSample> left, bool constrained, bool needCorner)
            where TSample : unmanaged
        {
            H264MappedIntraEdges<TSample> edges = new(this, plane, x, y, constrained);
            bool hasTop = !top.IsEmpty && edges.Read(0, -1, top[..width]);
            if (hasTop)
            {
                int group = 4 / HorizontalScale(plane);
                for (int index = width; index < topLength; index += group)
                {
                    Span<TSample> extension = top.Slice(index, group);
                    if (!edges.Read(index, -1, extension))
                    {
                        extension.Fill(top[width - 1]);
                    }
                }
            }
            bool hasLeft = !left.IsEmpty && edges.Read(-1, 0, left[..height]);
            Span<TSample> sample = stackalloc TSample[1];
            TSample? corner = needCorner && edges.Read(-1, -1, sample) ? sample[0] : null;
            return (hasTop, hasLeft, corner);
        }

        private void PredictMappedChromaDc<TSample>(int plane, int x, int y, Span<TSample> output, int height,
            bool constrained) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            const int BlockSize = 4;
            const int ChromaWidth = 8;
            H264MappedIntraEdges<TSample> edges = new(this, plane, x, y, constrained);
            Span<TSample> above = stackalloc TSample[ChromaWidth];
            Span<TSample> left = stackalloc TSample[BlockSize];
            ReadOnlySpan<TSample> topLeft = edges.Read(0, -1, above[..BlockSize])
                ? above[..BlockSize] : [];
            ReadOnlySpan<TSample> topRight = edges.Read(BlockSize, -1, above[BlockSize..])
                ? above[BlockSize..] : [];
            for (int row = 0; row < height; row += BlockSize)
            {
                ReadOnlySpan<TSample> beside = edges.Read(-1, row, left) ? left : [];
                (int first, int second) = H264IntraPrediction<TSample>.ChromaDcBand(topLeft, topRight, beside, row == 0, MaximumSample);
                Span<TSample> band = output.Slice(row * ChromaWidth, BlockSize * ChromaWidth);
                H264IntraPrediction<TSample>.WriteChromaDcBand(band, first, second);
            }
        }
    }
}
