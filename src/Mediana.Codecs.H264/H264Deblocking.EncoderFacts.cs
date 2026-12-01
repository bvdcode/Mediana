// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264Deblocking
    {
        internal static void ApplyCabacEncoderProgressive420(H264Picture picture, H264SliceHeader header,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> modes = picture.Modes;
            ReadOnlySpan<byte> counts = picture.Counts(0);
            H264StoredMotion motion = picture.MotionVectors(H264ReferenceList.L0);
            int stride = picture.Width;
            int blocks = stride / 4;
            int columns = stride / 16;
            scoped Span<H264EncoderBoundaryBlock> above = stackalloc H264EncoderBoundaryBlock[columns];
            scoped Span<byte> local = stackalloc byte[32];
            int qp = header.Qp;
            int cbQp = picture.ChromaQuantizer.ChromaValue(qp, header.Picture.ChromaQpOffset);
            int crQp = picture.ChromaQuantizer.ChromaValue(qp, header.Picture.SecondChromaQpOffset);
            H264DeblockingThresholds lumaFilter = Thresholds(qp, qp, header);
            H264DeblockingThresholds blueFilter = Thresholds(cbQp, cbQp, header);
            H264DeblockingThresholds redFilter = Thresholds(crQp, crQp, header);
            if (!CanFilter(in lumaFilter) && !CanFilter(in blueFilter) && !CanFilter(in redFilter))
            {
                return;
            }
            bool weakKernel = Sse2.IsSupported;
            Span<byte> luma = picture.Plane(0);
            Span<byte> blue = picture.Plane(1);
            Span<byte> red = picture.Plane(2);
            int chromaStride = stride / 2;
            for (int y = 0; y < picture.Height; y += 16)
            {
                H264EncoderBoundaryBlock left = default;
                for (int column = 0; column < columns; column++)
                {
                    token.ThrowIfCancellationRequested();
                    int first = y / 4 * blocks + column * 4;
                    H264EncoderBoundaryBlock current = H264EncoderBoundaryStrengths.Read(modes, counts, motion, first, blocks);
                    H264EncoderBoundaryBlock top = y == 0 ? default : above[column];
                    Vector128<byte> vertical = H264EncoderBoundaryStrengths.Build(current, left, true, column != 0);
                    Vector128<byte> horizontal = H264EncoderBoundaryStrengths.Build(current, top, false, y != 0);
                    above[column] = current;
                    left = current;
                    if ((vertical | horizontal) == Vector128<byte>.Zero)
                    {
                        continue;
                    }
                    vertical.CopyTo(local[..16]);
                    horizontal.CopyTo(local[16..]);
                    ApplyEncoderEdges(luma, stride, y * stride + column * 16, false, local, in lumaFilter, weakKernel);
                    int chromaOrigin = y / 2 * chromaStride + column * 8;
                    ApplyEncoderEdges(blue, chromaStride, chromaOrigin, true, local, in blueFilter, weakKernel);
                    ApplyEncoderEdges(red, chromaStride, chromaOrigin, true, local, in redFilter, weakKernel);
                }
            }
        }

        private static bool CanFilter(in H264DeblockingThresholds filter) => filter.Alpha != 0 && filter.Beta != 0;

        private static void ApplyEncoderEdges(Span<byte> plane, int stride, int origin, bool chroma,
            ReadOnlySpan<byte> edges, in H264DeblockingThresholds filter, bool weakKernel)
        {
            ApplyProgressiveDirection(plane, stride, origin, true, chroma, 4, edges[..16], in filter, in filter, weakKernel);
            ApplyProgressiveDirection(plane, stride, origin, false, chroma, 4, edges[16..], in filter, in filter, weakKernel);
        }
    }
}
