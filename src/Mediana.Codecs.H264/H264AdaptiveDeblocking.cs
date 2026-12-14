// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal static class H264AdaptiveDeblocking
    {
        public static void Apply(H264Picture picture, H264SliceHeader header, int endMacroblock,
            ref H264DeblockingContext context, scoped H264DeblockingTable table, CancellationToken cancellationToken)
        {
            for (int address = header.FirstMacroblock; address < endMacroblock; address++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ApplyMacroblock(picture, header, address, ref context, table);
            }
        }

        internal static void ApplyMacroblock(H264Picture picture, H264SliceHeader header, int address,
            ref H264DeblockingContext context, scoped H264DeblockingTable table)
        {
            (int x, int y, int rowStep) = picture.Grid.PixelOrigin(address, 16, 16);
            int edgeStep = !picture.Uses8x8Transform(address) || picture.Sequence.ChromaFormat == 2 ? 4 : 8;
            ApplyDirection(picture, header, address, x, y, rowStep, true, edgeStep, ref context, table);
            ApplyDirection(picture, header, address, x, y, rowStep, false, edgeStep, ref context, table);
        }

        private static void ApplyDirection(H264Picture picture, H264SliceHeader header, int address,
            int x, int y, int rowStep, bool vertical, int edgeStep, ref H264DeblockingContext context, scoped H264DeblockingTable table)
        {
            H264NeighbourLocation? previous = picture.Grid.SampleLocation(x - (vertical ? 1 : 0),
                y - (vertical ? 0 : rowStep), 16, 16);
            bool mixed = previous is H264NeighbourLocation p && picture.Grid.IsField(p.Address) != (rowStep == 2);
            bool external = !mixed && previous is H264NeighbourLocation neighbour &&
                (header.DeblockingIdc != 2 || picture.SharesSlice(address, neighbour.Address, header.FirstMacroblock));
            int previousAddress = previous?.Address ?? address;
            Span<byte> strengths = stackalloc byte[16];
            context.FillAdaptiveStrengths(address, previousAddress, rowStep == 2, vertical,
                external ? 0 : edgeStep, edgeStep, strengths);

            if (mixed)
            {
                FilterMixedBoundary(picture, header, address, x, y, rowStep, vertical, ref context, table);
            }
            if (!strengths.ContainsAnyExcept((byte)0))
            {
                return;
            }
            for (int plane = 0; plane < picture.PlaneCount; plane++)
            {
                H264Deblocking.ApplyEdges(picture, table, plane, address,
                    x / picture.HorizontalScale(plane), PlaneRow(picture, plane, y), vertical,
                    strengths, previousAddress, rowStep);
            }
        }

        // Subsample the pair origin without discarding the field parity.
        private static int PlaneRow(H264Picture picture, int plane, int y) =>
            (y & ~1) / picture.VerticalScale(plane) + (y & 1);

        private static void FilterMixedBoundary(H264Picture picture, H264SliceHeader header, int address,
            int x, int y, int rowStep, bool vertical, ref H264DeblockingContext context, scoped H264DeblockingTable table)
        {
            // A vertical edge joins alternating fields or consecutive halves of the frame pair.
            // A horizontal edge below a field pair has one pass per parity.
            int passes = vertical || rowStep == 1 ? 2 : 1;
            int passOffset = vertical && rowStep == 2 ? 16 : 1;
            Span<byte> strengths = stackalloc byte[4];
            for (int pass = 0; pass < passes; pass++)
            {
                int row = y + pass * passOffset;
                H264NeighbourLocation? previous = picture.Grid.SampleLocation(x - (vertical ? 1 : 0),
                    row - (vertical ? 0 : 2), 16, 16);
                if (previous is not H264NeighbourLocation p ||
                    (header.DeblockingIdc == 2 && !picture.SharesSlice(address, p.Address, header.FirstMacroblock)))
                {
                    continue;
                }

                H264NeighbourLocation q = picture.Grid.SampleLocation(x, row, 16, 16)
                    ?? throw new InvalidDataException("An adaptive deblocking edge exceeds the picture.");
                if (q.Address != address)
                {
                    throw new InvalidDataException("An adaptive deblocking edge left its macroblock.");
                }
                // Each strength covers four columns or two lines of the selected parity.
                int dx = vertical ? 0 : 4;
                int previousRows = vertical ? rowStep * 2 : 0;
                int currentRows = vertical ? 4 / rowStep : 0;
                for (int i = 0; i < strengths.Length; i++)
                {
                    H264NeighbourLocation a = new(p.Address, p.X + i * dx, p.Y + i * previousRows);
                    H264NeighbourLocation b = new(q.Address, q.X + i * dx, q.Y + i * currentRows);
                    strengths[i] = (byte)context.AdaptiveStrength(a, b, vertical);
                }
                for (int plane = 0; plane < picture.PlaneCount; plane++)
                {
                    FilterMixedPlane(picture, plane, x, row, vertical, strengths, table.Boundary(plane, p.Address, address));
                }
            }
        }

        private static void FilterMixedPlane(H264Picture picture, int plane, int x, int row, bool vertical,
            ReadOnlySpan<byte> strengths, in H264DeblockingThresholds thresholds)
        {
            if (thresholds.Alpha == 0 || thresholds.Beta == 0)
            {
                return;
            }
            int stride = picture.Stride(plane);
            int start = PlaneRow(picture, plane, row) * stride + x / picture.HorizontalScale(plane);
            int length = vertical ? 2 / picture.VerticalScale(plane) : 4 / picture.HorizontalScale(plane);
            bool chroma = plane != 0 && !picture.FullResolutionChroma;
            Span<byte> pixels = picture.Plane(plane);
            if (picture.SampleBytes == 1)
            {
                H264DeblockingFilter.Apply(pixels, start, 2 * stride, vertical, chroma, length, strengths, thresholds);
            }
            else
            {
                H264DeblockingFilter.Apply(MemoryMarshal.Cast<byte, ushort>(pixels), start, 2 * stride, vertical,
                    chroma, length, strengths, thresholds, picture.MaximumSample);
            }
        }
    }
}
