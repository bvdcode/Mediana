// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264SwitchingResiduals
    {
        private static ReadOnlySpan<byte> ZeroPrediction => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        public static void ReadIntra(ref H264BitReader bits, H264Picture target, H264SliceHeader header, int x, int y,
            int chromaMode, int pattern, int qp)
        {
            bool field = target.IsFieldMacroblock(x, y);
            bool constrained = header.Picture.ConstrainedIntraPrediction;
            H264CavlcResidualReader reader = new(target);
            Span<byte> prediction = stackalloc byte[128];
            Span<int> levels = stackalloc int[16];
            Span<int> transformed = stackalloc int[16];
            for (int index = 0; index < 16; index++)
            {
                (int xx, int yy) = H264Picture.LumaBlockPosition(index);
                int column = x + xx;
                int row = y + yy;
                int mode = target.Modes[target.BlockIndex(0, column, row)] & 127;
                ReadLevels(ref bits, reader, target, H264ResidualCategory.Luma4x4, 0, column, row, levels,
                    (pattern & (1 << (index / 4))) != 0);
                target.PredictLuma4x4(column, row, mode, prediction[..16], constrained);
                TransformPrediction(prediction, 4, transformed);
                CombineBlock(transformed, levels, qp, header.SwitchingQp, true, field);
                target.Reconstruct4x4(0, column, row, ZeroPrediction, 4, levels, header.SwitchingQp, field: field);
            }
            target.PredictChromaMacroblock(x / 2, y / 2, chromaMode, prediction, constrained);
            ReadChroma(ref bits, reader, target, header, x / 2, y / 2, pattern >> 4, qp, prediction, field);
        }

        public static void Read(ref H264BitReader bits, H264Picture target, H264SliceHeader header, int x, int y,
            int pattern, int qp, scoped ReadOnlySpan<byte> prediction)
        {
            bool field = target.IsFieldMacroblock(x, y);
            H264CavlcResidualReader reader = new(target);
            Span<int> levels = stackalloc int[16];
            Span<int> transformed = stackalloc int[16];
            for (int index = 0; index < 16; index++)
            {
                (int xx, int yy) = H264Picture.LumaBlockPosition(index);
                ReadLevels(ref bits, reader, target, H264ResidualCategory.Luma4x4, 0, x + xx, y + yy, levels,
                    (pattern & (1 << (index / 4))) != 0);
                TransformPrediction(prediction[(yy * 16 + xx)..], 16, transformed);
                CombineBlock(transformed, levels, qp, header.SwitchingQp, header.SwitchPrediction, field);
                target.Reconstruct4x4(0, x + xx, y + yy, ZeroPrediction, 4, levels, header.SwitchingQp, field: field);
            }
            ReadChroma(ref bits, reader, target, header, x / 2, y / 2, pattern >> 4, qp, prediction[256..], field);
        }

        private static void ReadChroma(ref H264BitReader bits, H264CavlcResidualReader reader, H264Picture target,
            H264SliceHeader header, int x, int y, int pattern, int qp, scoped ReadOnlySpan<byte> prediction, bool field)
        {
            Span<int> dcLevels = stackalloc int[8];
            dcLevels.Clear();
            if (pattern != 0)
            {
                reader.Read(ref bits, H264ResidualCategory.ChromaDc, 1, x, y, dcLevels[..4]);
                reader.Read(ref bits, H264ResidualCategory.ChromaDc, 2, x, y, dcLevels[4..]);
            }
            Span<int> transformed = stackalloc int[64];
            Span<int> scaledDc = stackalloc int[4];
            Span<int> acLevels = stackalloc int[15];
            for (int plane = 1; plane <= 2; plane++)
            {
                int planeStart = (plane - 1) * 64;
                int offset = plane == 1 ? header.Picture.ChromaQpOffset : header.Picture.SecondChromaQpOffset;
                int chromaQp = target.ChromaQuantizer.ChromaValue(qp, offset);
                int switchingQp = target.ChromaQuantizer.ChromaValue(header.SwitchingQp, offset);
                for (int index = 0; index < 4; index++)
                {
                    int xx = index % 2 * 4;
                    int yy = index / 2 * 4;
                    TransformPrediction(prediction[(planeStart + yy * 8 + xx)..], 8, transformed.Slice(index * 16, 16));
                }
                CombineChromaDc(transformed, dcLevels.Slice((plane - 1) * 4, 4), scaledDc, chromaQp,
                    switchingQp, header.SwitchPrediction);
                for (int index = 0; index < 4; index++)
                {
                    int xx = x + index % 2 * 4;
                    int yy = y + index / 2 * 4;
                    ReadLevels(ref bits, reader, target, H264ResidualCategory.ChromaAc, plane, xx, yy, acLevels, pattern == 2);
                    CombineBlock(transformed.Slice(index * 16, 16), acLevels, chromaQp, switchingQp, header.SwitchPrediction, field);
                    target.Reconstruct4x4(plane, xx, yy, ZeroPrediction, 4, acLevels, switchingQp, scaledDc[index], field);
                }
            }
        }

        private static void ReadLevels(ref H264BitReader bits, H264CavlcResidualReader reader, H264Picture target,
            H264ResidualCategory category, int plane, int x, int y, scoped Span<int> levels, bool coded)
        {
            int count = 0;
            if (coded)
            {
                count = reader.Read(ref bits, category, plane, x, y, levels);
            }
            else
            {
                levels.Clear();
            }
            target.StoreCount(plane, x, y, count);
        }

        private static void TransformPrediction(ReadOnlySpan<byte> prediction, int stride, Span<int> transformed)
        {
            Span<int> samples = stackalloc int[16];
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    samples[row * 4 + column] = prediction[row * stride + column];
                }
            }
            H264ForwardTransform.Transform4x4(samples, transformed);
        }

        private static void CombineBlock(ReadOnlySpan<int> transformed, Span<int> levels, int qp, int switchingQp,
            bool switchPrediction, bool field)
        {
            ReadOnlySpan<int> scan = H264CoefficientScans.FourByFour(field)[(16 - levels.Length)..];
            for (int index = 0; index < levels.Length; index++)
            {
                int position = scan[index];
                levels[index] = CombineLevel(transformed[position], levels[index], qp, switchingQp, position, switchPrediction, false);
            }
        }

        private static void CombineChromaDc(ReadOnlySpan<int> transformed, ReadOnlySpan<int> scanned, Span<int> scaledDc,
            int qp, int switchingQp, bool switchPrediction)
        {
            int topSum = transformed[0] + transformed[16];
            int topDifference = transformed[0] - transformed[16];
            int bottomSum = transformed[32] + transformed[48];
            int bottomDifference = transformed[32] - transformed[48];
            Span<int> levels = stackalloc int[4];
            levels[0] = CombineLevel(topSum + bottomSum, scanned[0], qp, switchingQp, 0, switchPrediction, true);
            levels[1] = CombineLevel(topDifference + bottomDifference, scanned[2], qp, switchingQp, 0, switchPrediction, true);
            levels[2] = CombineLevel(topSum - bottomSum, scanned[1], qp, switchingQp, 0, switchPrediction, true);
            levels[3] = CombineLevel(topDifference - bottomDifference, scanned[3], qp, switchingQp, 0, switchPrediction, true);
            H264InverseTransform.ChromaDc(levels, switchingQp, scaledDc);
        }

        private static int CombineLevel(int predicted, int level, int qp, int switchingQp, int position,
            bool switchPrediction, bool chromaDc)
        {
            if (switchPrediction)
            {
                return level + H264ForwardTransform.QuantizeSwitchingLevel(predicted, switchingQp, position, chromaDc);
            }
            // H.264 equations 8-416, 8-424 and 8-428.
            ReadOnlySpan<int> normalization = [16, 20, 25];
            int parity = (position & 1) + ((position >> 2) & 1);
            long scaledResidual = (long)level * H264InverseTransform.DefaultLevelScale4x4(qp, position) * normalization[parity];
            int value = predicted + checked((int)(scaledResidual >> (chromaDc ? 5 : 6)));
            return H264ForwardTransform.QuantizeSwitchingLevel(value, switchingQp, position, chromaDc);
        }
    }
}
