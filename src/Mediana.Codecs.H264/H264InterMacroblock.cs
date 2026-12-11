// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264InterMacroblock
    {
        // Rec. ITU-T H.264, Table 9-4 (4:2:0 inter coded_block_pattern).
        internal static ReadOnlySpan<byte> CodedPatterns =>
            [0, 16, 1, 2, 4, 8, 32, 3, 5, 10, 12, 15, 47, 7, 11, 13, 14, 6, 9, 31, 35, 37, 42, 44,
                33, 34, 36, 40, 39, 43, 45, 46, 17, 18, 20, 24, 19, 21, 26, 28, 23, 27, 29, 30, 22, 25, 38, 41];

        private static ReadOnlySpan<byte> LumaPatterns => [0, 1, 2, 4, 8, 3, 5, 10, 12, 15, 7, 11, 13, 14, 6, 9];

        private static int ReadPattern(ref H264BitReader bits, H264Picture target) => target.HasSubsampledChroma
            ? CodedPatterns[bits.ReadUe(47)] : LumaPatterns[bits.ReadUe(15)];

        public static void Read(ref H264BitReader bits, H264Picture target, H264SliceHeader header,
            IReadOnlyList<H264ReferencePicture?> references, int address, ref int qp, bool skip = false)
        {
            int type = skip ? 0 : bits.ReadUe(30);
            if (type >= 5)
            {
                H264IntraMacroblock.Read(ref bits, target, header, address, type - 5, ref qp);
                return;
            }
            (int x, int y) = target.Grid.Position(address);
            Span<byte> prediction = stackalloc byte[target.MacroblockBytes];
            if (skip)
            {
                target.Quantizers[address] = (byte)qp;
                if (header.Kind == H264SliceKind.Sp)
                {
                    H264InterPrediction.PredictSkip(target, header, references, x, y, prediction);
                    H264SwitchingResiduals.Read(ref bits, target, header, x, y, 0, qp, prediction);
                }
                else
                {
                    H264InterPrediction.ReconstructSkip(target, header, references, x, y, prediction);
                }
                return;
            }
            bool noSmallPartitions = H264InterPrediction.Read(ref bits, new H264CavlcPredictionReader(), target, header, references, x, y, type, prediction);
            ReadResidual(ref bits, target, header, address, ref qp, prediction, noSmallPartitions);
        }

        public static void ReadResidual(ref H264BitReader bits, H264Picture target, H264SliceHeader header, int address,
            ref int qp, scoped ReadOnlySpan<byte> prediction, bool noSmallPartitions)
        {
            (int x, int y) = target.Grid.Position(address);
            int pattern = ReadPattern(ref bits, target);
            if ((pattern & 15) != 0 && header.Picture.Transform8x8 && noSmallPartitions && bits.ReadFlag())
            {
                target.Set8x8Transform(address, true);
            }
            if (pattern != 0)
            {
                H264Quantizer quantizer = target.LumaQuantizer;
                qp = quantizer.ApplyDelta(qp, bits.ReadSe(quantizer.MinimumDelta, quantizer.MaximumDelta));
            }
            target.Quantizers[address] = (byte)qp;
            if (header.Kind == H264SliceKind.Sp)
            {
                H264SwitchingResiduals.Read(ref bits, target, header, x, y, pattern, qp, prediction);
            }
            else
            {
                H264Residuals.ReadInter(ref bits, new H264CavlcResidualReader(target), target, header.Picture, x, y, pattern, qp, prediction);
            }
        }

    }
}
