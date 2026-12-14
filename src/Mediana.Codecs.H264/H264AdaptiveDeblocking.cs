// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal static class H264AdaptiveDeblocking
    {
        public static void Apply(H264Picture picture, H264SliceHeader header, int endMacroblock,
            ref H264DeblockingContext context, CancellationToken cancellationToken)
        {
            for (int address = header.FirstMacroblock; address < endMacroblock; address++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ApplyMacroblock(picture, header, address, ref context);
            }
        }

        internal static void ApplyMacroblock(H264Picture picture, H264SliceHeader header, int address, ref H264DeblockingContext context)
        {
            (int x, int y, int rowStep) = picture.Grid.PixelOrigin(address, 16, 16);
            int edgeStep = !picture.Uses8x8Transform(address) || picture.Sequence.ChromaFormat == 2 ? 4 : 8;
            ApplyDirection(picture, header, address, x, y, rowStep, true, edgeStep, ref context);
            ApplyDirection(picture, header, address, x, y, rowStep, false, edgeStep, ref context);
        }

        private static void ApplyDirection(H264Picture picture, H264SliceHeader header, int address,
            int x, int y, int rowStep, bool vertical, int edgeStep, ref H264DeblockingContext context)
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

            if (!mixed && !strengths.ContainsAnyExcept((byte)0))
            {
                return;
            }
            for (int plane = 0; plane < picture.PlaneCount; plane++)
            {
                int width = 16 / picture.HorizontalScale(plane);
                int height = 16 / picture.VerticalScale(plane);
                (int planeX, int planeY, _) = picture.Grid.PixelOrigin(address, width, height);
                if (mixed)
                {
                    FilterMixedBoundary(picture, header, address, plane, planeX, planeY, rowStep, vertical, ref context);
                }
                H264Deblocking.ApplyEdges(picture, header, plane, address, planeX, planeY, vertical,
                    strengths, previousAddress, rowStep);
            }
        }

        private static void FilterMixedBoundary(H264Picture picture, H264SliceHeader header, int address, int plane,
            int x, int y, int rowStep, bool vertical, ref H264DeblockingContext context)
        {
            // A frame block below a field pair meets both parities at its top edge.
            int passes = !vertical && rowStep == 1 ? 2 : 1;
            int step = vertical ? rowStep : 2;
            for (int pass = 0; pass < passes; pass++)
            {
                if (picture.SampleBytes == 1)
                {
                    FilterEdge(picture, header, address, plane, picture.Plane(plane), x, y + pass, step, vertical, ref context);
                }
                else
                {
                    FilterEdge(picture, header, address, plane, MemoryMarshal.Cast<byte, ushort>(picture.Plane(plane)),
                        x, y + pass, step, vertical, ref context);
                }
            }
        }

        private static void FilterEdge<TSample>(H264Picture picture, H264SliceHeader header, int address, int plane,
            Span<TSample> pixels, int x, int y, int rowStep, bool vertical, ref H264DeblockingContext context)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int horizontalScale = picture.HorizontalScale(plane);
            int verticalScale = picture.VerticalScale(plane);
            int width = 16 / horizontalScale;
            int height = 16 / verticalScale;
            int length = vertical ? height : width;
            int stride = picture.Stride(plane);
            int step = vertical ? 1 : stride * rowStep;
            for (int sample = 0; sample < length; sample++)
            {
                int qx = vertical ? x : x + sample;
                int qy = vertical ? y + sample * rowStep : y;
                H264NeighbourLocation? previous = picture.Grid.SampleLocation(qx - (vertical ? 1 : 0),
                    qy - (vertical ? 0 : rowStep), width, height);
                if (previous is not H264NeighbourLocation p ||
                    (header.DeblockingIdc == 2 && !picture.SharesSlice(address, p.Address, header.FirstMacroblock)))
                {
                    continue;
                }
                H264NeighbourLocation q = picture.Grid.SampleLocation(qx, qy, width, height)
                    ?? throw new InvalidDataException("An adaptive deblocking edge exceeds the picture.");
                if (q.Address != address)
                {
                    throw new InvalidDataException("An adaptive deblocking edge left its macroblock.");
                }
                H264NeighbourLocation lumaP = new(p.Address, p.X * horizontalScale, p.Y * verticalScale);
                H264NeighbourLocation lumaQ = new(q.Address, q.X * horizontalScale, q.Y * verticalScale);
                int strength = context.AdaptiveStrength(lumaP, lumaQ, vertical);
                if (strength == 0)
                {
                    continue;
                }
                H264DeblockingThresholds thresholds = H264Deblocking.Thresholds(picture, header, plane, p.Address, q.Address);
                H264DeblockingFilter.Filter(pixels, qy * stride + qx, step, thresholds.Alpha, thresholds.Beta,
                    thresholds.Clipping(strength), strength == 4, plane != 0 && !picture.FullResolutionChroma, picture.MaximumSample);
            }
        }
    }
}
