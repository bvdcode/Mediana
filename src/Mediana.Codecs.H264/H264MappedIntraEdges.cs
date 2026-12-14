// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264MappedIntraEdges<TSample> where TSample : unmanaged
    {
        private readonly H264Picture picture;
        private readonly ReadOnlySpan<TSample> pixels;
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
            pixels = MemoryMarshal.Cast<byte, TSample>(picture.Plane(plane));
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

        public bool Read(int offsetX, int offsetY, scoped Span<TSample> edge)
        {
            bool vertical = offsetX == -1;
            int start = position + offsetY * pitch + offsetX;
            int group = (vertical ? height : width) / 4;
            for (int index = 0; index < edge.Length;)
            {
                int nx = localX + offsetX + (vertical ? 0 : index);
                int ny = localY + offsetY + (vertical ? index : 0);
                int origin = modeOrigin;
                bool mixed = false;
                if ((uint)nx >= (uint)width || (uint)ny >= (uint)height)
                {
                    if (picture.Grid.Neighbour(address, nx, ny, width, height, picture.FirstMacroblock, field, picture.SliceOwners)
                        is not H264NeighbourLocation neighbour || (excludeSwitching && picture.IsSwitchingIntra(neighbour.Address)))
                    {
                        return false;
                    }
                    (int x, int y) = picture.Grid.Position(neighbour.Address);
                    origin = picture.BlockIndex(0, x, y);
                    nx = neighbour.X;
                    ny = neighbour.Y;
                    mixed = vertical && picture.Grid.IsField(neighbour.Address) != field;
                }
                int blockX = width == 16 ? nx >> 2 : nx >> 1;
                int blockY = height == 16 ? ny >> 2 : ny >> 1;
                int block = origin + blockY * modeStride + blockX;
                byte mode = modes[block];
                if (mode >= 128 || (constrained && mode == H264Picture.InterMode))
                {
                    return false;
                }

                // Availability follows 4x4 luma blocks. Mixed vertical edges can alternate fields on each row.
                int within = (vertical ? ny : nx) & (group - 1);
                int count = mixed ? 1 : Math.Min(group - within, edge.Length - index);
                if (vertical)
                {
                    for (int row = index; row < index + count; row++)
                    {
                        edge[row] = pixels[start + row * pitch];
                    }
                }
                else
                {
                    pixels.Slice(start + index, count).CopyTo(edge[index..]);
                }
                index += count;
            }
            return true;
        }
    }
}
