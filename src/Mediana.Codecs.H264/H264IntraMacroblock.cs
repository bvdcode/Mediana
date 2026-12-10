// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal static class H264IntraMacroblock
    {
        // Rec. ITU-T H.264, Table 9-4 (4:2:0 intra coded_block_pattern).
        internal static ReadOnlySpan<byte> CodedPatterns =>
            [47, 31, 15, 0, 23, 27, 29, 30, 7, 11, 13, 14, 39, 43, 45, 46, 16, 3, 5, 10, 12, 19, 21, 26,
                28, 35, 37, 42, 44, 1, 2, 4, 8, 17, 18, 20, 24, 6, 9, 22, 25, 32, 33, 34, 36, 40, 38, 41];

        private static ReadOnlySpan<byte> LumaPatterns => [15, 0, 7, 11, 13, 14, 3, 5, 10, 12, 1, 2, 4, 8, 6, 9];

        internal static int ReadPattern(ref H264BitReader bits, H264Picture target) => target.HasSubsampledChroma
            ? CodedPatterns[bits.ReadUe(47)] : LumaPatterns[bits.ReadUe(15)];

        internal static int Intra16Pattern(H264Picture target, int type)
        {
            int chromaPattern = (type - 1) / 4 % 3;
            if (chromaPattern != 0 && !target.HasSubsampledChroma)
            {
                throw new InvalidDataException("The H.264 intra macroblock signals chroma residuals outside a subsampled chroma array.");
            }
            return (type - 1) / 12 * 15 + (chromaPattern << 4);
        }

        public static void ReadSi(ref H264BitReader bits, H264Picture target, H264SliceHeader header, int address, ref int qp)
        {
            int type = bits.ReadUe(26);
            if (type == 0)
            {
                target.SetSwitchingIntra(address);
                Read(ref bits, target, header, address, 0, ref qp, switching: true);
            }
            else
            {
                Read(ref bits, target, header, address, type - 1, ref qp);
            }
        }

        public static void Read(ref H264BitReader bits, H264Picture target, H264SliceHeader header, int address, int type,
            ref int qp, bool switching = false)
        {
            (int x, int y) = target.Grid.Position(address);
            if (type == 25)
            {
                ReadPcm(ref bits, target, x, y);
                target.Quantizers[address] = (byte)target.LumaQuantizer.Offset;
                return;
            }
            bool intra16 = type != 0;
            bool transform8x8 = !intra16 && header.Picture.Transform8x8 && bits.ReadFlag();
            target.Set8x8Transform(address, transform8x8);
            int blockCount = transform8x8 ? 4 : 16;
            for (int index = 0; index < blockCount; index++)
            {
                (int blockX, int blockY) = transform8x8 ? (index % 2 * 8, index / 2 * 8) : H264Picture.LumaBlockPosition(index);
                int mode = 2;
                if (!intra16)
                {
                    int predicted = target.PredictedMode(x + blockX, y + blockY, header.Picture.ConstrainedIntraPrediction);
                    mode = predicted;
                    if (!bits.ReadFlag())
                    {
                        int remaining = (int)bits.ReadBits(3);
                        mode = remaining < predicted ? remaining : remaining + 1;
                    }
                }
                if (transform8x8)
                {
                    target.SetLuma8x8Mode(x + blockX, y + blockY, mode);
                }
                else
                {
                    target.SetLumaMode(x + blockX, y + blockY, mode);
                }
            }
            int chromaMode = target.HasSubsampledChroma ? bits.ReadUe(3) : 0;
            int pattern = intra16 ? Intra16Pattern(target, type) : ReadPattern(ref bits, target);
            if (intra16 || pattern != 0)
            {
                H264Quantizer quantizer = target.LumaQuantizer;
                qp = quantizer.ApplyDelta(qp, bits.ReadSe(quantizer.MinimumDelta, quantizer.MaximumDelta));
            }
            target.Quantizers[address] = (byte)qp;
            if (switching)
            {
                H264SwitchingResiduals.ReadIntra(ref bits, target, header, x, y, chromaMode, pattern, qp);
            }
            else
            {
                H264IntraReconstruction.Read(ref bits, new H264CavlcResidualReader(target), target, header, x, y, type, chromaMode, pattern, qp);
            }
        }

        internal static void ReadPcm(ref H264BitReader bits, H264Picture target, int x, int y)
        {
            bits.AlignZero();
            for (int plane = 0; plane < target.PlaneCount; plane++)
            {
                int size = 16 / target.HorizontalScale(plane);
                int verticalScale = target.VerticalScale(plane);
                int height = 16 / verticalScale;
                int address = target.Grid.Address(x, y);
                (int planeX, int planeY, int rowStep) = target.Grid.PixelOrigin(address, size, height);
                int stride = target.Stride(plane);
                Span<byte> pixels = target.Plane(plane);
                for (int row = 0; row < height; row++)
                {
                    for (int column = 0; column < size; column++)
                    {
                        int index = (planeY + row * rowStep) * stride + planeX + column;
                        int bitDepth = plane == 0 ? target.Sequence.LumaBitDepth : target.Sequence.ChromaBitDepth;
                        uint sample = bits.ReadBits(bitDepth);
                        if (target.SampleBytes == 1)
                        {
                            pixels[index] = (byte)sample;
                        }
                        else
                        {
                            MemoryMarshal.Cast<byte, ushort>(pixels)[index] = (ushort)sample;
                        }
                    }
                }
                for (int row = 0; row < height; row += 4)
                {
                    for (int column = 0; column < size; column += 4)
                    {
                        int position = target.BlockIndex(plane, x / target.HorizontalScale(plane) + column, y / verticalScale + row);
                        target.StoreCount(plane, position, 16);
                        if (plane == 0)
                        {
                            target.Modes[position] = 2;
                        }
                    }
                }
            }
        }

    }
}
