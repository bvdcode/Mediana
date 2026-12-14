// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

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
            int width = 16 / horizontalScale;
            int height = 16 / verticalScale;
            int address = Grid.Address(x * horizontalScale, y * verticalScale);
            (int originX, int originY, int step) = Grid.PixelOrigin(address, width, height);
            return ((originY + y % height * step) * stride + originX + x % width, stride * step);
        }

        public H264NeighbourLocation? Neighbour(int plane, int x, int y, int offsetX, int offsetY)
        {
            int horizontalScale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            int width = 16 / horizontalScale;
            int height = 16 / verticalScale;
            int address = Grid.Address(x * horizontalScale, y * verticalScale);
            return Grid.Neighbour(address, x % width + offsetX, y % height + offsetY, width, height, FirstMacroblock, owners: SliceOwners);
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
            int width, int height, int topLength, Span<TSample> top, Span<TSample> left, bool constrained)
            where TSample : unmanaged
        {
            ReadOnlySpan<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(plane));
            bool hasTop = ReadMappedEdge(pixels, plane, x, y, 0, -1, constrained, top[..width]);
            if (hasTop)
            {
                int group = 4 / HorizontalScale(plane);
                for (int index = width; index < topLength; index += group)
                {
                    Span<TSample> extension = top.Slice(index, group);
                    if (!ReadMappedEdge(pixels, plane, x, y, index, -1, constrained, extension))
                    {
                        extension.Fill(top[width - 1]);
                    }
                }
            }
            bool hasLeft = ReadMappedEdge(pixels, plane, x, y, -1, 0, constrained, left[..height]);
            Span<TSample> sample = stackalloc TSample[1];
            TSample? corner = ReadMappedEdge(pixels, plane, x, y, -1, -1, constrained, sample) ? sample[0] : null;
            return (hasTop, hasLeft, corner);
        }

        private void PredictMappedChromaDc<TSample>(int plane, int x, int y, Span<TSample> output, int height,
            bool constrained) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            const int BlockSize = 4;
            const int ChromaWidth = 8;
            ReadOnlySpan<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(plane));
            Span<TSample> above = stackalloc TSample[ChromaWidth];
            Span<TSample> left = stackalloc TSample[BlockSize];
            ReadOnlySpan<TSample> topLeft = ReadMappedEdge(pixels, plane, x, y, 0, -1, constrained, above[..BlockSize])
                ? above[..BlockSize] : [];
            ReadOnlySpan<TSample> topRight = ReadMappedEdge(pixels, plane, x, y, BlockSize, -1, constrained, above[BlockSize..])
                ? above[BlockSize..] : [];
            for (int row = 0; row < height; row += BlockSize)
            {
                ReadOnlySpan<TSample> beside = ReadMappedEdge(pixels, plane, x, y, -1, row, constrained, left) ? left : [];
                (int first, int second) = H264IntraPrediction<TSample>.ChromaDcBand(topLeft, topRight, beside, row == 0, MaximumSample);
                Span<TSample> band = output.Slice(row * ChromaWidth, BlockSize * ChromaWidth);
                H264IntraPrediction<TSample>.WriteChromaDcBand(band, first, second);
            }
        }

        private bool ReadMappedEdge<TSample>(ReadOnlySpan<TSample> pixels, int plane, int x, int y,
            int offsetX, int offsetY, bool constrained, Span<TSample> edge) where TSample : unmanaged
        {
            bool vertical = offsetX == -1;
            int horizontalScale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            int width = 16 / horizontalScale;
            int height = 16 / verticalScale;
            int address = Grid.Address(x * horizontalScale, y * verticalScale);
            int localX = x % width + offsetX;
            int localY = y % height + offsetY;
            int stride = Stride(plane);
            int group = 4 / (vertical ? verticalScale : horizontalScale);
            int rowStep = vertical && Grid.IsField(address) ? 2 : 1;
            for (int index = 0; index < edge.Length;)
            {
                int nx = vertical ? localX : localX + index;
                int ny = vertical ? localY + index : localY;
                if (Grid.Neighbour(address, nx, ny, width, height, FirstMacroblock, owners: SliceOwners)
                    is not H264NeighbourLocation neighbour)
                {
                    return false;
                }

                H264NeighbourLocation luma = neighbour with { X = neighbour.X * horizontalScale, Y = neighbour.Y * verticalScale };
                byte mode = Modes[NeighbourBlockIndex(0, luma)];
                if (mode >= 128 || (constrained && (mode == InterMode ||
                    (HasSwitchingIntra && IsSwitchingIntra(neighbour.Address) && !IsSwitchingIntra(address)))))
                {
                    return false;
                }

                (int originX, int originY, int step) = Grid.PixelOrigin(neighbour.Address, width, height);
                int position = (originY + neighbour.Y * step) * stride + originX + neighbour.X;
                // Availability follows 4x4 luma blocks. A mixed vertical edge can alternate fields on each row.
                int within = (vertical ? neighbour.Y : neighbour.X) % group;
                int count = vertical && step != rowStep ? 1 : Math.Min(group - within, edge.Length - index);
                if (vertical)
                {
                    for (int row = 0; row < count; row++)
                    {
                        edge[index + row] = pixels[position + row * step * stride];
                    }
                }
                else
                {
                    pixels.Slice(position, count).CopyTo(edge[index..]);
                }
                index += count;
            }
            return true;
        }
    }
}
