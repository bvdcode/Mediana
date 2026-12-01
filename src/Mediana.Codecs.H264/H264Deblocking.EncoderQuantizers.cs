// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264Deblocking
    {
        public static void ApplyVariableQuantizerCabacEncoder(H264Picture picture, H264SliceHeader header, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> quantizers = picture.Quantizers;
            int firstFilterable = FirstFilterableQuantizer(picture, header);
            if (!quantizers.ContainsAnyInRange((byte)firstFilterable, byte.MaxValue))
            {
                return;
            }
            ReadOnlySpan<byte> modes = picture.Modes;
            ReadOnlySpan<byte> counts = picture.Counts(0);
            H264StoredMotion motion = picture.MotionVectors(H264ReferenceList.L0);
            int stride = picture.Width;
            int blocks = stride / 4;
            int columns = stride / 16;
            scoped Span<H264EncoderBoundaryBlock> above = stackalloc H264EncoderBoundaryBlock[columns];
            scoped Span<byte> strengths = stackalloc byte[32];
            Span<byte> vertical = strengths[..16];
            Span<byte> horizontal = strengths[16..];
            Span<H264DeblockingThresholds> thresholds = stackalloc H264DeblockingThresholds[52];
            Span<ushort> chromaQps = stackalloc ushort[52];
            FillProgressiveThresholds(picture, header, thresholds, chromaQps);
            bool weakKernel = Sse2.IsSupported;
            Span<byte> luma = picture.Plane(0);
            Span<byte> blue = picture.Plane(1);
            Span<byte> red = picture.Plane(2);
            int chromaStride = stride / 2;
            for (int y = 0, address = 0; y < picture.Height; y += 16)
            {
                H264EncoderBoundaryBlock left = default;
                for (int column = 0; column < columns; column++, address++)
                {
                    token.ThrowIfCancellationRequested();
                    int first = y / 4 * blocks + column * 4;
                    H264EncoderBoundaryBlock current = H264EncoderBoundaryStrengths.Read(modes, counts, motion, first, blocks);
                    H264EncoderBoundaryBlock top = y == 0 ? default : above[column];
                    int qp = quantizers[address];
                    int leftQp = column == 0 ? qp : quantizers[address - 1];
                    int topQp = y == 0 ? qp : quantizers[address - columns];
                    if (qp >= firstFilterable || leftQp >= firstFilterable || topQp >= firstFilterable)
                    {
                        Vector128<byte> verticalFields = H264EncoderBoundaryStrengths.Build(current, left, true, column != 0);
                        Vector128<byte> horizontalFields = H264EncoderBoundaryStrengths.Build(current, top, false, y != 0);
                        if ((verticalFields | horizontalFields) != Vector128<byte>.Zero)
                        {
                            verticalFields.CopyTo(vertical);
                            horizontalFields.CopyTo(horizontal);
                            ApplyProgressivePlane(luma, stride, y * stride + column * 16, false, 4,
                                qp, leftQp, topQp, vertical, horizontal, thresholds, weakKernel);
                            int origin = y / 2 * chromaStride + column * 8;
                            int chroma = chromaQps[qp];
                            int leftChroma = chromaQps[leftQp];
                            int topChroma = chromaQps[topQp];
                            ApplyProgressivePlane(blue, chromaStride, origin, true, 4, chroma & 255, leftChroma & 255,
                                topChroma & 255, vertical, horizontal, thresholds, weakKernel);
                            ApplyProgressivePlane(red, chromaStride, origin, true, 4, chroma >> 8, leftChroma >> 8,
                                topChroma >> 8, vertical, horizontal, thresholds, weakKernel);
                        }
                    }
                    above[column] = left = current;
                }
            }
        }
    }
}
