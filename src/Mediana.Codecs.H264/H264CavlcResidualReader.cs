// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal readonly struct H264CavlcResidualReader(H264Picture target) : IH264ResidualReader
    {
        public int Read(ref H264BitReader bits, H264ResidualCategory category, int plane, int x, int y, scoped Span<int> coefficients)
        {
            if (category == H264ResidualCategory.Luma8x8)
            {
                return ReadLuma8x8(ref bits, plane, x, y, coefficients);
            }
            return H264Cavlc.Read(ref bits, coefficients,
                category == H264ResidualCategory.ChromaDc ? -coefficients.Length / 4 : target.NeighbourCount(plane, x, y), MaximumPrefix(plane));
        }

        internal int LumaMaximumPrefix => MaximumPrefix(0);

        internal int MaximumPrefix(int plane) => target.Sequence.Profile switch
        {
            66 or 77 or 88 => 15,
            _ => 11 + (plane == 0 ? target.Sequence.LumaBitDepth : target.Sequence.ChromaBitDepth)
        };

        internal static bool SupportsRasterByteLuma(H264Picture picture) =>
            !picture.HasPackedResiduals && picture.Sequence.FrameMbsOnly && picture.SampleBytes == 1;

        internal static bool SupportsRaster420(H264Picture picture) =>
            !picture.HasPackedResiduals && picture.Sequence.FrameMbsOnly && picture.Sequence.ChromaFormat == 1 &&
            picture.Sequence.LumaBitDepth == 8 && picture.Sequence.ChromaBitDepth == 8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int NeighbourCount(ReadOnlySpan<byte> counts, int block, int stride, bool left, bool top)
        {
            int leftCount = left ? counts[block - 1] : 0;
            int topCount = top ? counts[block - stride] : 0;
            return left && top ? (leftCount + topCount + 1) >> 1 : leftCount + topCount;
        }

        private int ReadLuma8x8(ref H264BitReader bits, int plane, int x, int y, scoped Span<int> coefficients)
        {
            if (coefficients.Length != 64)
            {
                throw new ArgumentException("CAVLC 8x8 residuals require 64 coefficients.", nameof(coefficients));
            }
            Span<int> block = stackalloc int[16];
            int total = 0;
            for (int index = 0; index < 4; index++)
            {
                int blockX = x + index % 2 * 4;
                int blockY = y + index / 2 * 4;
                int count = H264Cavlc.Read(ref bits, block, target.NeighbourCount(plane, blockX, blockY), MaximumPrefix(plane));
                target.Counts(plane)[target.BlockIndex(plane, blockX, blockY)] = (byte)count;
                total += count;
                for (int position = 0; position < 16; position++)
                {
                    coefficients[position * 4 + index] = block[position];
                }
            }
            return total;
        }
    }
}
