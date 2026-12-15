// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264Deblocking
    {
        private const uint StrongBoundaryMask = 0x04040404u;

        private static void ApplyRaster(H264Picture picture, H264SliceHeader header, int endMacroblock,
            int firstFilterable, ref H264DeblockingContext context, scoped ReadOnlySpan<H264DeblockingThresholds> thresholds,
            scoped ReadOnlySpan<ushort> chromaQps, CancellationToken token)
        {
            ReadOnlySpan<byte> quantizers = picture.Quantizers;
            Span<byte> yPlane = picture.Plane(0);
            bool hasChroma = picture.HasChroma;
            Span<byte> cbPlane = hasChroma ? picture.Plane(1) : [];
            Span<byte> crPlane = hasChroma ? picture.Plane(2) : [];
            int lumaStride = picture.Stride(0);
            int chromaStride = picture.Stride(1);
            int horizontalScale = picture.ChromaHorizontalScale;
            int verticalScale = picture.ChromaVerticalScale;
            bool subsampled = picture.HasSubsampledChroma;
            bool fullHeight422 = subsampled && verticalScale == 1;
            int chromaColumnStep = 16 / horizontalScale;
            int chromaRowStep = 16 / verticalScale * chromaStride;
            int columns = header.Sequence.WidthInMbs;
            int first = header.FirstMacroblock;
            (int row, int column) = Math.DivRem(first, columns);
            int x = column * 16;
            int y = row * 16;
            int width = columns * 16;
            int chromaRow = row * chromaRowStep;
            int chromaOrigin = chromaRow + column * chromaColumnStep;
            Span<byte> strengths = stackalloc byte[32];
            int maximum = picture.MaximumSample;
            for (int address = first; address < endMacroblock; address++)
            {
                token.ThrowIfCancellationRequested();
                int qp = quantizers[address];
                int left = x == 0 ? qp : quantizers[address - 1];
                int top = address < columns ? qp : quantizers[address - columns];
                if (qp >= firstFilterable || left >= firstFilterable || top >= firstFilterable)
                {
                    int lumaStep = picture.Uses8x8Transform(address) ? 8 : 4;
                    int strengthStep = fullHeight422 ? 4 : lumaStep;
                    int firstVertical = FirstFilterEdge(picture, header, address, x, 1, strengthStep);
                    int firstHorizontal = FirstFilterEdge(picture, header, address, y, columns, strengthStep);
                    context.BeginMacroblock(address);
                    Span<byte> vertical = strengths[..16];
                    Span<byte> horizontal = strengths[16..];
                    context.FillRasterStrengths(x, y, firstVertical, firstHorizontal, strengthStep, vertical, horizontal);

                    if (strengths.ContainsAnyExcept((byte)0))
                    {
                        ApplyRasterPlane(yPlane, lumaStride, y * lumaStride + x, 1, 1, lumaStep,
                            qp, left, top, vertical, horizontal, thresholds, maximum);
                        if (hasChroma)
                        {
                            int edgeStep = subsampled ? 4 : lumaStep;
                            int chroma = chromaQps[qp];
                            int chromaLeft = chromaQps[left];
                            int chromaTop = chromaQps[top];
                            ApplyRasterPlane(cbPlane, chromaStride, chromaOrigin, horizontalScale, verticalScale,
                                edgeStep, chroma & 255, chromaLeft & 255, chromaTop & 255,
                                vertical, horizontal, thresholds, maximum);
                            ApplyRasterPlane(crPlane, chromaStride, chromaOrigin, horizontalScale, verticalScale,
                                edgeStep, chroma >> 8, chromaLeft >> 8, chromaTop >> 8,
                                vertical, horizontal, thresholds, maximum);
                        }
                    }
                }
                x += 16;
                chromaOrigin += chromaColumnStep;
                if (x == width)
                {
                    x = 0;
                    y += 16;
                    chromaRow += chromaRowStep;
                    chromaOrigin = chromaRow;
                }
            }
        }

        private static void ApplyRasterPlane(Span<byte> pixels, int stride, int origin, int horizontalScale,
            int verticalScale, int edgeStep, int qp, int leftQp, int topQp, ReadOnlySpan<byte> vertical,
            ReadOnlySpan<byte> horizontal, ReadOnlySpan<H264DeblockingThresholds> thresholds, int maximum)
        {
            bool subsampled = horizontalScale != 1;
            ApplyDirection(pixels, stride, origin, true, subsampled, edgeStep, vertical,
                in thresholds[(qp + leftQp + 1) >> 1], in thresholds[qp], maximum, horizontalScale, 4 / verticalScale);
            ApplyDirection(pixels, stride, origin, false, subsampled, edgeStep, horizontal,
                in thresholds[(qp + topQp + 1) >> 1], in thresholds[qp], maximum, verticalScale, 4 / horizontalScale);
        }

        private static void ApplyDirection(Span<byte> pixels, int stride, int origin, bool vertical,
            bool chroma, int edgeStep, ReadOnlySpan<byte> strengths, in H264DeblockingThresholds outside,
            in H264DeblockingThresholds inside, int maximum, int scale, int segmentLength)
        {
            int step = vertical ? 1 : stride;
            int size = scale == 1 ? 16 : 8;
            for (int edge = 0; edge < size; edge += edgeStep)
            {
                ReadOnlySpan<byte> strength = strengths.Slice(edge * scale, 4);
                uint groups = BinaryPrimitives.ReadUInt32LittleEndian(strength);
                if (groups == 0)
                {
                    continue;
                }
                ref readonly H264DeblockingThresholds threshold = ref (edge == 0 ? ref outside : ref inside);
                if (threshold.Alpha == 0 || threshold.Beta == 0)
                {
                    continue;
                }
                int position = origin + edge * step;
                if (maximum > byte.MaxValue)
                {
                    H264DeblockingFilter.Apply(MemoryMarshal.Cast<byte, ushort>(pixels), position, stride,
                        vertical, chroma, segmentLength, strength, threshold, maximum);
                }
                else if (Sse2.IsSupported && !chroma && (groups & StrongBoundaryMask) == 0)
                {
                    H264DeblockingVector.WeakLuma16(pixels, position, stride, vertical, groups, threshold);
                }
                else if (chroma && segmentLength == 2 && Ssse3.IsSupported)
                {
                    H264DeblockingVector.Chroma8(pixels, position, stride, vertical, groups, threshold);
                }
                else if (chroma && vertical && segmentLength == 4 && Ssse3.IsSupported)
                {
                    H264DeblockingVector.Chroma16Vertical(pixels, position, stride, groups, threshold);
                }
                else
                {
                    H264DeblockingFilter.Apply(pixels, position, stride, vertical, chroma, segmentLength, strength, threshold);
                }
            }
        }
    }
}
