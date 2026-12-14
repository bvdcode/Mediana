// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264IntraReconstruction
    {
        public static void Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            H264SliceHeader header, int x, int y, int type, int chromaMode, int pattern, int qp)
            where TReader : IH264ResidualReader
        {
            H264InverseTransform.ValidateQp(qp, target.Sequence.LumaBitDepth);
            ReadLuma(ref bits, reader, target, x, y, type, pattern, qp, header.Picture.ConstrainedIntraPrediction);
            if (target.FullResolutionChroma)
            {
                for (int plane = 1; plane < 3; plane++)
                {
                    for (int index = 0; index < 16; index++)
                    {
                        (int blockX, int blockY) = H264Picture.LumaBlockPosition(index);
                        target.Modes[target.BlockIndex(0, x + blockX, y + blockY)] |= 128;
                    }
                    int offset = plane == 1 ? header.Picture.ChromaQpOffset : header.Picture.SecondChromaQpOffset;
                    int chromaQp = target.ChromaQuantizer.ChromaValue(qp - target.LumaQuantizer.Offset, offset);
                    ReadLuma(ref bits, reader, target, x, y, type, pattern, chromaQp, header.Picture.ConstrainedIntraPrediction, plane);
                }
                return;
            }
            if (target.HasChroma)
            {
                ReadChroma(ref bits, reader, target, header.Picture, x / 2, y / target.ChromaVerticalScale, chromaMode, pattern >> 4, qp);
            }
        }

        private static void ReadLuma<TReader>(ref H264BitReader bits, TReader reader, H264Picture target, int x, int y, int type, int pattern, int qp, bool constrained, int plane = 0)
            where TReader : IH264ResidualReader
        {
            if (type != 0)
            {
                H264Intra16Reconstruction.Read(ref bits, reader, target, plane, x, y, (type - 1) % 4, pattern & 15, qp, constrained);
                return;
            }
            if (target.Uses8x8Transform(target.Grid.Address(x, y)))
            {
                H264Luma8x8Reconstruction.Read(ref bits, reader, target, x, y, pattern, qp, true, constrained, [], plane);
                return;
            }
            if (target.SampleBytes == 1)
            {
                H264Intra4x4<byte>.Read(ref bits, reader, target, plane, x, y, pattern, qp, constrained);
            }
            else
            {
                H264Intra4x4<ushort>.Read(ref bits, reader, target, plane, x, y, pattern, qp, constrained);
            }
        }

        private static void ReadChroma<TReader>(ref H264BitReader bits, TReader reader, H264Picture target, H264PictureParameterSet picture,
            int x, int y, int mode, int pattern, int qp)
            where TReader : IH264ResidualReader
        {
            if (mode == 0 && pattern == 2 && target.SupportsPackedByteChroma)
            {
                H264IntraChromaAcReconstruction.Read(ref bits, reader, target, picture, x, y, qp);
                return;
            }
            bool localCavlc = typeof(TReader) == typeof(H264CavlcResidualReader) &&
                H264CavlcResidualReader.SupportsRaster420(target);
            if (mode == 0 && pattern <= 1 && (target.SupportsPackedByteChroma || localCavlc))
            {
                Span<int> dc = pattern == 0 ? [] : stackalloc int[8];
                if (pattern == 1)
                {
                    H264Residuals.ReadChromaDc420(ref bits, reader, target, picture, x, y, qp, intra: true, dc);
                }
                target.WriteIntraChromaDc(x, y, picture.ConstrainedIntraPrediction, dc);
                return;
            }
            int planeBytes = target.ChromaMacroblockBytes;
            Span<byte> prediction = stackalloc byte[2 * planeBytes];
            target.PredictChromaMacroblock(x, y, mode, prediction, picture.ConstrainedIntraPrediction);
            H264Residuals.ReadChroma(ref bits, reader, target, picture, x, y, pattern, qp, prediction, intra: true);
        }

    }
}
