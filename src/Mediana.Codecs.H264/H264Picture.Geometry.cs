// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public bool IsFieldMacroblock(int x, int y) => Layout.MacroblockAdaptiveFrameField
            ? Grid.IsField(Grid.Address(x, y)) : Layout.IsField;

        private (int Offset, int Stride) SampleLocation(int plane, int x, int y)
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

        private int NeighbourBlockIndex(int plane, H264NeighbourLocation neighbour)
        {
            (int x, int y) = Grid.Position(neighbour.Address);
            return BlockIndex(plane, x / HorizontalScale(plane) + neighbour.X, y / VerticalScale(plane) + neighbour.Y);
        }

        private int MappedNeighbourCount(int plane, int x, int y)
        {
            H264NeighbourLocation? left = Neighbour(plane, x, y, -1, 0);
            H264NeighbourLocation? top = Neighbour(plane, x, y, 0, -1);
            Span<byte> counts = Counts(plane);
            int leftCount = left is H264NeighbourLocation l ? counts[NeighbourBlockIndex(plane, l)] : 0;
            int topCount = top is H264NeighbourLocation t ? counts[NeighbourBlockIndex(plane, t)] : 0;
            return left is null ? topCount : top is null ? leftCount : (leftCount + topCount + 1) >> 1;
        }

        public int MappedCodedBlockContext(int plane, int x, int y, bool intra)
        {
            int unavailable = intra ? 1 : 0;
            H264NeighbourLocation? left = Neighbour(plane, x, y, -1, 0);
            H264NeighbourLocation? top = Neighbour(plane, x, y, 0, -1);
            Span<byte> counts = Counts(plane);
            int leftFlag = left is H264NeighbourLocation l ? (counts[NeighbourBlockIndex(plane, l)] != 0 ? 1 : 0) : unavailable;
            int topFlag = top is H264NeighbourLocation t ? (counts[NeighbourBlockIndex(plane, t)] != 0 ? 1 : 0) : unavailable;
            return leftFlag + 2 * topFlag;
        }

        private int MappedPredictedMode(int x, int y, bool constrained)
        {
            if (Neighbour(0, x, y, -1, 0) is not H264NeighbourLocation left ||
                Neighbour(0, x, y, 0, -1) is not H264NeighbourLocation top)
            {
                return 2;
            }
            int leftMode = Modes[NeighbourBlockIndex(0, left)] & 127;
            int topMode = Modes[NeighbourBlockIndex(0, top)] & 127;
            if (leftMode == 127 || topMode == 127 || (constrained && (leftMode == InterMode || topMode == InterMode)))
            {
                return 2;
            }
            return Math.Min(leftMode == InterMode ? 2 : leftMode, topMode == InterMode ? 2 : topMode);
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
