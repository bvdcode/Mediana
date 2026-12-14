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
            (int x, int y) = picture.Grid.Position(address);
            bool field = picture.Grid.IsField(address);
            int left = ResolveNeighbour(picture, header, address, x == 0 ? -1 : address - 2, field, out bool mixedLeft);
            int above = address - picture.Sequence.WidthInMbs * 2;
            if (!field)
            {
                // A frame-coded pair shares one horizontal edge between its two members.
                above = (address & 1) == 0 ? above + 1 : address - 1;
            }
            int top = ResolveNeighbour(picture, header, address, above, field, out bool mixedTop);
            if (!mixedLeft && !mixedTop && !table.CanFilter(address, left, top))
            {
                return;
            }

            int lumaStep = picture.Uses8x8Transform(address) ? 8 : 4;
            int edgeStep = picture.Sequence.ChromaFormat == 2 ? 4 : lumaStep;
            Span<byte> strengths = stackalloc byte[32];
            Span<byte> vertical = strengths[..16];
            Span<byte> horizontal = strengths[16..];
            context.FillAdaptiveStrengths(address, left, top, x, y, field, edgeStep, vertical, horizontal);
            int step = field ? 2 : 1;
            int row = field ? (y & ~31) + (address & 1) : y;
            if (mixedLeft)
            {
                FilterMixedBoundary(picture, header, address, x, row, step, true, ref context, table);
            }
            if (mixedTop)
            {
                // Both horizontal passes must see the result of all vertical filtering.
                ApplyDirection(picture, address, x, row, step, true, left, vertical, table);
                FilterMixedBoundary(picture, header, address, x, row, step, false, ref context, table);
                ApplyDirection(picture, address, x, row, step, false, top, horizontal, table);
                return;
            }
            if (!strengths.ContainsAnyExcept((byte)0))
            {
                return;
            }

            H264Deblocking.ApplyBlockPlanes(picture, table, address, left, top, x, row, step, lumaStep,
                vertical, horizontal);
        }

        private static int ResolveNeighbour(H264Picture picture, H264SliceHeader header, int address,
            int candidate, bool field, out bool mixed)
        {
            mixed = candidate >= 0 && picture.Grid.IsField(candidate) != field;
            if (candidate < 0 || mixed)
            {
                return -1;
            }
            return header.DeblockingIdc == 2 && !picture.SharesSlice(address, candidate, header.FirstMacroblock)
                ? -1 : candidate;
        }

        private static void ApplyDirection(H264Picture picture, int address, int x, int y, int rowStep,
            bool vertical, int previousAddress, ReadOnlySpan<byte> strengths, H264DeblockingTable table)
        {
            if (!strengths.ContainsAnyExcept((byte)0))
            {
                return;
            }
            for (int plane = 0; plane < picture.PlaneCount; plane++)
            {
                H264Deblocking.ApplyEdges(picture, table, plane, address,
                    x / picture.HorizontalScale(plane), H264Deblocking.PlaneRow(y, picture.VerticalScale(plane)),
                    vertical, strengths, previousAddress, rowStep);
            }
        }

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
            int start = H264Deblocking.PlaneRow(row, picture.VerticalScale(plane)) * stride + x / picture.HorizontalScale(plane);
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
