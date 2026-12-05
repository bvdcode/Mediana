// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcChroma420
    {
        private const int Side = 8;
        private const int BlockSide = 4;

        internal static void ReadAc(ref H264BitReader bits, H264Picture target, H264PictureParameterSet picture,
            int x, int y, int qp, scoped ReadOnlySpan<byte> prediction, bool intra)
        {
            int stride = target.Width / 2;
            int origin = y * stride + x;
            Span<byte> blue = target.Plane(1)[origin..];
            Span<byte> red = target.Plane(2)[origin..];
            H264CavlcResidualReader reader = new(target);
            Span<int> dc = stackalloc int[8];
            H264Residuals.ReadChromaDc420(ref bits, reader, target, picture, x, y, qp, intra, dc);
            int blockStride = stride / BlockSide;
            int first = y / BlockSide * blockStride + x / BlockSide;
            bool hasLeft = target.IsInCurrentSlice(x * 2 - 1, y * 2);
            bool hasTop = target.IsInCurrentSlice(x * 2, y * 2 - 1);
            int maximumPrefix = reader.MaximumPrefix(1);
            Span<int> coefficients = stackalloc int[15];
            for (int plane = 1; plane <= 2; plane++)
            {
                Span<byte> output = plane == 1 ? blue : red;
                ReadOnlySpan<byte> planePrediction = prediction[((plane - 1) * Side * Side)..];
                int offset = plane == 1 ? picture.ChromaQpOffset : picture.SecondChromaQpOffset;
                int chromaQp = target.ChromaQuantizer.ChromaValue(qp - target.LumaQuantizer.Offset, offset);
                ReadOnlySpan<byte> scaling = target.Scaling4x4(plane, intra);
                Span<byte> counts = target.Counts(plane);
                for (int index = 0; index < 4; index++)
                {
                    int column = index & 1;
                    int row = index >> 1;
                    int position = first + row * blockStride + column;
                    bool left = column != 0 || hasLeft;
                    bool top = row != 0 || hasTop;
                    int context = H264CavlcResidualReader.NeighbourCount(counts, position, blockStride, left, top);
                    int count = H264Cavlc.Read(ref bits, coefficients, context, maximumPrefix);
                    counts[position] = (byte)count;
                    int bx = column * BlockSide;
                    int by = row * BlockSide;
                    int scaledDc = dc[(plane - 1) * 4 + index];
                    ReadOnlySpan<byte> predicted = planePrediction[(by * Side + bx)..];
                    Span<byte> pixels = output[(by * stride + bx)..];
                    if (count == 0 && scaledDc == 0)
                    {
                        H264BlockRows.Copy(predicted, Side, pixels, stride, BlockSide, BlockSide);
                    }
                    else if (!scaling.IsEmpty || !H264InverseTransform.TryReconstructFrame4x4(
                        coefficients, chromaQp, scaledDc, predicted, Side, pixels, stride, hasAc: count > 0))
                    {
                        target.Reconstruct4x4(plane, x + bx, y + by, predicted, Side, coefficients, chromaQp, scaledDc, scaling: scaling);
                    }
                }
            }
        }
    }
}
