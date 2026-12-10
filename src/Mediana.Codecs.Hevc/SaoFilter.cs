// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Reads CTB offsets and applies them after deblocking using original neighbouring rows.
    /// </summary>
    /// <remarks>
    /// CTB parameters belong to the picture and are published with completed CTUs. Row storage is rented
    /// only during filtering and returned even when filtering fails. In-place writes never
    /// become neighbour inputs. CTB coordinates are in luma units; component coordinates
    /// follow the coded horizontal and vertical subsampling. Picture edges have no edge-offset neighbours.
    /// </remarks>
    internal class SaoFilter
    {
        private readonly HevcSliceHeader slice;
        private readonly SaoParameters[] parameters;
        private readonly int columns;
        private readonly int components;
        private readonly bool enabled;
        private readonly bool lumaEnabled;
        private readonly bool chromaEnabled;
        private readonly bool canDisableLoopFilter;
        private readonly PicturePartitions? partitions;

        public SaoFilter(HevcSliceHeader slice, PicturePartitions? partitions = null)
        {
            this.slice = slice;
            this.partitions = partitions;
            int ctb = 1 << slice.Picture.Sequence.Log2Ctb;
            columns = ((slice.Picture.Sequence.Width + ctb) - 1) / ctb;
            int rows = ((slice.Picture.Sequence.Height + ctb) - 1) / ctb;
            components = slice.Picture.Sequence.ChromaFormat == 0 ? 1 : 3;
            canDisableLoopFilter = slice.Picture.TransquantBypass || slice.Picture.Sequence.Pcm is { LoopFilterDisabled: true };
            lumaEnabled = slice.SaoLuma;
            chromaEnabled = slice.SaoChroma;
            if (partitions is not null)
            {
                foreach (HevcSliceHeader segment in partitions.Slices)
                {
                    lumaEnabled |= segment.SaoLuma;
                    chromaEnabled |= segment.SaoChroma;
                }
            }
            enabled = lumaEnabled || chromaEnabled;
            parameters = enabled ? new SaoParameters[checked(columns * rows * components)] : Array.Empty<SaoParameters>();
        }

        public void ReadCtb(int x, int y, HevcCabacReader reader)
        {
            if (!enabled)
            {
                return;
            }
            int ctb = 1 << slice.Picture.Sequence.Log2Ctb;
            HevcSliceHeader currentSlice = partitions?.SliceAt(x * ctb, y * ctb) ?? slice;
            if (!currentSlice.SaoLuma && !currentSlice.SaoChroma)
            {
                return;
            }
            int current = ((y * columns) + x) * components;
            int previous = ReadMerge(x, y, current, ctb, reader);
            if (previous >= 0)
            {
                Array.Copy(parameters, previous, parameters, current, components);
                return;
            }

            for (int component = 0; component < components; component++)
            {
                if (component == 0 ? currentSlice.SaoLuma : currentSlice.SaoChroma)
                {
                    int offsetShift = component == 0 ? currentSlice.Picture.SaoLumaOffsetShift : currentSlice.Picture.SaoChromaOffsetShift;
                    SequenceParameters sequence = currentSlice.Picture.Sequence;
                    int depth = component == 0 ? sequence.LumaBitDepth : sequence.ChromaBitDepth;
                    parameters[current + component] = SaoParameters.Read(reader, component, depth,
                        component == 2 ? parameters[current + 1] : default, offsetShift);
                }
            }
        }

        public void Apply(DecodedPicture picture, CodingBlockMap blocks)
        {
            if (!enabled)
            {
                return;
            }
            if (lumaEnabled)
            {
                ApplyPlane(picture.Luma, blocks, 0);
            }
            if (chromaEnabled && picture.Cb is not null)
            {
                ApplyPlane(picture.Cb, blocks, 1);
            }
            if (chromaEnabled && picture.Cr is not null)
            {
                ApplyPlane(picture.Cr, blocks, 2);
            }
        }

        private void ApplyPlane(SamplePlane plane, CodingBlockMap blocks, int component)
        {
            switch (plane.BitDepth)
            {
                case 8:
                    ApplyPlane<byte>(plane.ByteView, blocks, component, plane.BitDepth);
                    break;
                case 10:
                case 12:
                case 14:
                case 16:
                    ApplyPlane<ushort>(plane.WordView, blocks, component, plane.BitDepth);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported component sample depth.");
            }
        }

        private void ApplyPlane<TSample>(SamplePlaneView<TSample> plane, CodingBlockMap blocks, int component, int depth)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int scaleX = component == 0 ? 1 : slice.Picture.Sequence.SubWidthC;
            int scaleY = component == 0 ? 1 : slice.Picture.Sequence.SubHeightC;
            int ctbWidth = (1 << slice.Picture.Sequence.Log2Ctb) / scaleX;
            int ctbHeight = (1 << slice.Picture.Sequence.Log2Ctb) / scaleY;
            TSample[] buffer = ArrayPool<TSample>.Shared.Rent(checked(plane.Width * 2));
            try
            {
                for (int y = 0; y < plane.Height; y++)
                {
                    Span<TSample> current = buffer.AsSpan((y & 1) * plane.Width, plane.Width);
                    plane.Row(y).CopyTo(current);
                    ReadOnlySpan<TSample> above = y == 0 ? ReadOnlySpan<TSample>.Empty : buffer.AsSpan(((y - 1) & 1) * plane.Width, plane.Width);
                    ReadOnlySpan<TSample> below = (y + 1) == plane.Height ? ReadOnlySpan<TSample>.Empty : plane.Row(y + 1);
                    Span<TSample> output = plane.Row(y);
                    ReadOnlySpan<bool> disabled = canDisableLoopFilter ? blocks.LoopFilterDisabledRow(y * scaleY) : [];
                    int parameterRow = ((y / ctbHeight) * columns * components) + component;
                    for (int start = 0, index = parameterRow; start < plane.Width; start += ctbWidth, index += components)
                    {
                        SaoParameters parameter = parameters[index];
                        if (parameter.Type == 0)
                        {
                            continue;
                        }

                        int end = Math.Min(start + ctbWidth, plane.Width);
                        if (parameter.Type == 1)
                        {
                            SaoKernel.Apply<TSample>(parameter, depth, output, current, [], [], start, end, 0, disabled, 4 / scaleX);
                        }
                        else
                        {
                            ApplyEdge<TSample>(parameter, depth, output, above, current, below,
                                y, start, end, scaleX, scaleY, disabled);
                        }
                    }
                }
            }
            finally
            {
                ArrayPool<TSample>.Shared.Return(buffer);
            }
        }

        private static ReadOnlySpan<TSample> NeighbourRow<TSample>(ReadOnlySpan<TSample> above, ReadOnlySpan<TSample> current, ReadOnlySpan<TSample> below, int dy)
            where TSample : unmanaged
        {
            switch (dy)
            {
                case -1:
                    return above;
                case 0:
                    return current;
                case 1:
                    return below;
                default:
                    throw new ArgumentOutOfRangeException(nameof(dy));
            }
        }

        private static void Direction(int edge, out int dx, out int dy)
        {
            switch (edge)
            {
                case 0:
                    dx = -1;
                    dy = 0;
                    break;
                case 1:
                    dx = 0;
                    dy = -1;
                    break;
                case 2:
                    dx = -1;
                    dy = -1;
                    break;
                case 3:
                    dx = 1;
                    dy = -1;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(edge));
            }
        }

        private int ReadMerge(int x, int y, int current, int ctb, HevcCabacReader reader)
        {
            int previous = -1;
            if ((x > 0) && (partitions is null || partitions.SamePredictionRegion((x - 1) * ctb, y * ctb, x * ctb, y * ctb)) && reader.Read(CabacElement.SaoMerge))
            {
                previous = current - components;
            }
            else if ((y > 0) && (partitions is null || partitions.SamePredictionRegion(x * ctb, (y - 1) * ctb, x * ctb, y * ctb)) && reader.Read(CabacElement.SaoMerge))
            {
                previous = current - (columns * components);
            }
            return previous;
        }

        private void ApplyEdge<TSample>(SaoParameters parameter, int depth, Span<TSample> output,
            ReadOnlySpan<TSample> above, ReadOnlySpan<TSample> current, ReadOnlySpan<TSample> below,
            int y, int start, int end, int scaleX, int scaleY, ReadOnlySpan<bool> disabled)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            Direction(parameter.Edge, out int dx, out int dy);
            if (dy != 0 && (above.IsEmpty || below.IsEmpty))
            {
                return;
            }

            ReadOnlySpan<TSample> first = NeighbourRow<TSample>(above, current, below, dy);
            ReadOnlySpan<TSample> second = NeighbourRow<TSample>(above, current, below, -dy);
            int firstX = Math.Max(start, Math.Abs(dx));
            int lastX = Math.Min(end, output.Length - Math.Abs(dx));
            int cellWidth = 4 / scaleX;
            if (firstX >= lastX)
            {
                return;
            }
            if (partitions is not null)
            {
                // Only the end samples of a CTB row can have neighbours across a CTB column.
                bool left = dx != 0 && firstX == start;
                bool right = dx != 0 && lastX == end;
                if (dy != 0 && !CanFilterEdge(partitions, start, y, 0, dy, scaleX, scaleY))
                {
                    if (left && CanFilterEdge(partitions, firstX, y, dx, dy, scaleX, scaleY))
                    {
                        SaoKernel.Apply<TSample>(parameter, depth, output, current, first, second, firstX, firstX + 1, dx, disabled, cellWidth);
                    }
                    int corner = lastX - 1;
                    if (right && (!left || corner != firstX) && CanFilterEdge(partitions, corner, y, dx, dy, scaleX, scaleY))
                    {
                        SaoKernel.Apply<TSample>(parameter, depth, output, current, first, second, corner, lastX, dx, disabled, cellWidth);
                    }
                    return;
                }
                if (left && !CanFilterEdge(partitions, firstX, y, dx, dy, scaleX, scaleY))
                {
                    firstX++;
                }
                if (right && !CanFilterEdge(partitions, lastX - 1, y, dx, dy, scaleX, scaleY))
                {
                    lastX--;
                }
            }
            SaoKernel.Apply<TSample>(parameter, depth, output, current, first, second, firstX, lastX, dx, disabled, cellWidth);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanFilterEdge(PicturePartitions regions, int x, int y, int dx, int dy, int scaleX, int scaleY) =>
            regions.CanFilter(x * scaleX, y * scaleY, (x + dx) * scaleX, (y + dy) * scaleY) &&
            regions.CanFilter(x * scaleX, y * scaleY, (x - dx) * scaleX, (y - dy) * scaleY);
    }
}
