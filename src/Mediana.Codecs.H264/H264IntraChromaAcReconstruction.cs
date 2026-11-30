// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.H264
{
    internal static class H264IntraChromaAcReconstruction
    {
        internal static void Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            H264PictureParameterSet picture, int x, int y, int qp)
            where TReader : IH264ResidualReader
        {
            Span<int> dc = stackalloc int[8];
            Span<int> coefficients = stackalloc int[15];
            Span<byte> prediction = stackalloc byte[16];
            Span<byte> left = stackalloc byte[8];
            H264Residuals.ReadChromaDc420(ref bits, reader, target, picture, x, y, qp, intra: true, dc);
            (bool topAvailable, bool leftAvailable) =
                target.ChromaDcNeighbours(x, y, picture.ConstrainedIntraPrediction);
            int stride = target.Stride(1);
            int origin = y * stride + x;
            for (int plane = 1; plane <= 2; plane++)
            {
                Span<byte> pixels = target.Plane(plane);
                if (leftAvailable)
                {
                    for (int row = 0; row < 8; row++)
                    {
                        left[row] = pixels[origin + row * stride - 1];
                    }
                }
                ReadOnlySpan<byte> topLeft = topAvailable ? pixels.Slice(origin - stride, 4) : [];
                ReadOnlySpan<byte> topRight = topAvailable ? pixels.Slice(origin - stride + 4, 4) : [];
                int offset = plane == 1 ? picture.ChromaQpOffset : picture.SecondChromaQpOffset;
                int chromaQp = target.ChromaQuantizer.ChromaValue(qp - target.LumaQuantizer.Offset, offset);
                ReadOnlySpan<byte> scaling = target.Scaling4x4(plane, intra: true);
                for (int band = 0; band < 2; band++)
                {
                    int row = band * 4;
                    ReadOnlySpan<byte> beside = leftAvailable ? left.Slice(row, 4) : [];
                    (int first, int second) = H264IntraPrediction<byte>.ChromaDcBand(topLeft, topRight, beside, band == 0, 255);
                    ReadBand(ref bits, reader, target, plane, x, y + row, first, second,
                        dc.Slice((plane - 1) * 4 + band * 2, 2), chromaQp, pixels[(origin + row * stride)..],
                        stride, coefficients, prediction, scaling);
                }
            }
        }

        private static void ReadBand<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            int plane, int x, int y, int first, int second, scoped ReadOnlySpan<int> dc, int qp,
            Span<byte> output, int stride, scoped Span<int> coefficients, scoped Span<byte> prediction,
            scoped ReadOnlySpan<byte> scaling)
            where TReader : IH264ResidualReader
        {
            int leftCount = reader.Read(ref bits, H264ResidualCategory.ChromaAc, plane, x, y, coefficients);
            if (leftCount != 0)
            {
                prediction.Fill((byte)first);
                target.Reconstruct4x4(plane, x, y, prediction, 4, coefficients, qp, dc[0], scaling: scaling);
            }
            int rightCount = reader.Read(ref bits, H264ResidualCategory.ChromaAc, plane, x + 4, y, coefficients);
            if (leftCount == 0 && rightCount == 0)
            {
                ulong row = H264ChromaDcReconstruction.PackConstant(first, dc[0])
                    | (ulong)H264ChromaDcReconstruction.PackConstant(second, dc[1]) << 32;
                for (int line = 0; line < 4; line++)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(output[(line * stride)..], row);
                }
                return;
            }
            if (leftCount == 0)
            {
                WriteConstant(output, stride, H264ChromaDcReconstruction.PackConstant(first, dc[0]));
            }
            if (rightCount == 0)
            {
                WriteConstant(output[4..], stride, H264ChromaDcReconstruction.PackConstant(second, dc[1]));
                return;
            }
            prediction.Fill((byte)second);
            target.Reconstruct4x4(plane, x + 4, y, prediction, 4, coefficients, qp, dc[1], scaling: scaling);
        }

        private static void WriteConstant(Span<byte> output, int stride, uint row)
        {
            for (int line = 0; line < 4; line++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(output[(line * stride)..], row);
            }
        }
    }
}
