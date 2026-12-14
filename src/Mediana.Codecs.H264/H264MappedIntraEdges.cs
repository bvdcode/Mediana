// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264MappedIntraEdges
    {
        private readonly H264Picture picture;
        private readonly ReadOnlySpan<byte> planeBytes;
        private readonly ReadOnlySpan<byte> modes;
        private readonly int address;
        private readonly int width;
        private readonly int height;
        private readonly int localX;
        private readonly int localY;
        private readonly int modeOrigin;
        private readonly int modeStride;
        private readonly int position;
        private readonly int pitch;
        private readonly bool field;
        private readonly bool constrained;
        private readonly bool excludeSwitching;

        public H264MappedIntraEdges(H264Picture picture, int plane, int x, int y, bool constrained)
        {
            this.picture = picture;
            this.constrained = constrained;
            planeBytes = picture.Plane(plane);
            modes = picture.Modes;
            int horizontal = picture.HorizontalScale(plane);
            int vertical = picture.VerticalScale(plane);
            width = 16 / horizontal;
            height = 16 / vertical;
            localX = x & (width - 1);
            localY = y & (height - 1);
            int lumaX = x * horizontal;
            int lumaY = y * vertical;
            address = picture.Grid.Address(lumaX, lumaY);
            (int row, int step) = picture.Grid.PixelRow(address, y, height);
            field = step == 2;
            excludeSwitching = constrained && picture.HasSwitchingIntra && !picture.IsSwitchingIntra(address);
            modeStride = picture.Width / 4;
            modeOrigin = picture.BlockIndex(0, lumaX & ~15, lumaY & ~15);
            int stride = picture.Stride(plane);
            pitch = stride * step;
            position = row * stride + x;
        }

        public int Position => position;
        public int Pitch => pitch;

        public bool CanRead(int offsetX, int offsetY, int length)
        {
            bool vertical = offsetX == -1;
            int nx = localX + offsetX;
            int ny = localY + offsetY;
            if (!TryLocate(nx, ny, out int block, out bool mixed))
            {
                return false;
            }

            // Each aligned prediction edge fits one macroblock. A mixed left edge can alternate fields on every row.
            if (vertical && mixed)
            {
                for (int row = 1; row < length; row++)
                {
                    if (!TryLocate(nx, ny + row, out _, out _))
                    {
                        return false;
                    }
                }
            }
            else
            {
                int group = (vertical ? height : width) >> 2;
                int step = vertical ? modeStride : 1;
                for (int index = group; index < length; index += group)
                {
                    block += step;
                    if (!Available(block))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public int TopMask8x8() => TopGroups(0, 4) | (TopGroups(16, 2) << 4);

        private int TopGroups(int offset, int count)
        {
            if (!Locate(offset, -1, out int first, out _))
            {
                return 0;
            }
            int mask = 0;
            for (int index = 0; index < count; index++)
            {
                if (Available(first + index))
                {
                    mask |= 1 << index;
                }
            }
            return mask;
        }

        public bool Read<TSample>(int offsetX, int offsetY, scoped Span<TSample> edge) where TSample : unmanaged
        {
            if (!CanRead(offsetX, offsetY, edge.Length))
            {
                return false;
            }
            ReadOnlySpan<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(planeBytes);
            int start = position + offsetY * pitch + offsetX;
            if (offsetX == -1)
            {
                for (int row = 0; row < edge.Length; row++)
                {
                    edge[row] = pixels[start + row * pitch];
                }
            }
            else
            {
                pixels.Slice(start, edge.Length).CopyTo(edge);
            }
            return true;
        }

        private bool TryLocate(int nx, int ny, out int block, out bool mixed) =>
            Locate(nx, ny, out block, out mixed) && Available(block);

        private bool Locate(int nx, int ny, out int block, out bool mixed)
        {
            int origin = modeOrigin;
            mixed = false;
            if ((uint)nx >= (uint)width || (uint)ny >= (uint)height)
            {
                if (picture.Grid.Neighbour(address, nx, ny, width, height, picture.FirstMacroblock,
                    picture.Layout.MacroblockAdaptiveFrameField ? field : null, picture.SliceOwners)
                    is not H264NeighbourLocation neighbour || (excludeSwitching && picture.IsSwitchingIntra(neighbour.Address)))
                {
                    block = 0;
                    return false;
                }
                (int x, int y) = picture.Grid.Position(neighbour.Address);
                origin = picture.BlockIndex(0, x, y);
                mixed = nx < 0 && picture.Grid.IsField(neighbour.Address) != field;
                nx = neighbour.X;
                ny = neighbour.Y;
            }
            int blockX = width == 16 ? nx >> 2 : nx >> 1;
            int blockY = height == 16 ? ny >> 2 : ny >> 1;
            block = origin + blockY * modeStride + blockX;
            return true;
        }

        private bool Available(int block)
        {
            byte mode = modes[block];
            return mode < 128 && (!constrained || mode != H264Picture.InterMode);
        }
    }
}
