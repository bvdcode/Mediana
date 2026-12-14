// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264Luma8x8Reconstruction
    {
        public static void Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            int x, int y, int pattern, int qp, bool intra, bool constrained, scoped ReadOnlySpan<byte> macroPrediction, int plane = 0)
            where TReader : IH264ResidualReader
        {
            H264InverseTransform.ValidateQp(qp, target.Sequence.LumaBitDepth);
            bool field = target.IsFieldMacroblock(x, y);
            ReadOnlySpan<byte> scaling = target.Scaling8x8(plane, intra);
            bool usePrepared = scaling.IsEmpty && plane == 0 && H264VectorInverse8x8.SupportsPrepared(qp, target.Sequence.LumaBitDepth);
            Span<int> coefficients = stackalloc int[64];
            Span<byte> prediction = intra ? stackalloc byte[64 * target.SampleBytes] : [];
            H264Intra8x8 edges = intra ? new(target, plane, x, y, constrained) : default;
            for (int index = 0; index < 4; index++)
            {
                int blockX = x + index % 2 * 8;
                int blockY = y + index / 2 * 8;
                bool coded = (pattern & (1 << index)) != 0;
                H264ResidualSymmetry symmetry = H264ResidualSymmetry.None;
                int dcLevel = 0;
                bool prepared = coded && usePrepared &&
                    reader.TryReadPreparedLuma8x8(ref bits, blockX, blockY, qp, coefficients, out symmetry, out dcLevel);
                if (coded && !prepared)
                {
                    int count = reader.Read(ref bits, H264ResidualCategory.Luma8x8, plane, blockX, blockY, coefficients);
                    coded = count != 0;
                    dcLevel = count == 1 ? coefficients[0] : 0;
                }
                scoped ReadOnlySpan<byte> predicted;
                int predictionStride;
                if (intra)
                {
                    int mode = target.Modes[target.BlockIndex(0, blockX, blockY)] & 127;
                    if (mode <= 2 && (!coded || dcLevel != 0))
                    {
                        int correction = coded ? H264InverseTransform8x8.DcResidual(dcLevel, qp, scaling) : 0;
                        edges.Predict(index, mode, [], correction);
                        target.CompleteIntra8x8(plane, blockX, blockY, !coded);
                        continue;
                    }
                    edges.Predict(index, mode, prediction);
                    predicted = prediction;
                    predictionStride = 8;
                }
                else
                {
                    predicted = macroPrediction[(((blockY - y) * 16 + blockX - x) * target.SampleBytes)..];
                    predictionStride = 16;
                }
                if (!coded)
                {
                    target.WriteZeroResidualBlock(plane, blockX, blockY, 8, predicted, predictionStride);
                    continue;
                }
                if (dcLevel != 0)
                {
                    int delta = H264InverseTransform8x8.DcResidual(dcLevel, qp, scaling);
                    target.WriteConstant8x8(plane, blockX, blockY, predicted, predictionStride, delta);
                    continue;
                }
                if (prepared)
                {
                    target.WritePreparedLuma8x8(blockX, blockY, predicted, predictionStride, coefficients, symmetry);
                }
                else
                {
                    target.ReconstructLuma8x8(plane, blockX, blockY, predicted, predictionStride, coefficients, qp, field, scaling);
                }
            }
        }
    }
}
