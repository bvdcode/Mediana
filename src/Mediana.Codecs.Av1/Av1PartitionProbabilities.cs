// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal static class Av1PartitionProbabilities
    {
        internal static Span<ushort> Get(Span<ushort> probabilities, int log, int context)
        {
            (int offset, int length) = log switch
            {
                1 => (Av1DefaultCdfs.Partition8Offset, 5),
                2 => (Av1DefaultCdfs.Partition16Offset, 11),
                3 => (Av1DefaultCdfs.Partition32Offset, 11),
                4 => (Av1DefaultCdfs.Partition64Offset, 11),
                5 => (Av1DefaultCdfs.Partition128Offset, 9),
                _ => throw new InvalidDataException("The AV1 partition size is invalid.")
            };
            return probabilities.Slice(offset + context * length, length);
        }

        internal static void FillBoundary(ReadOnlySpan<ushort> cdf, bool hasColumns, Span<ushort> boundary)
        {
            int shared = Mass(cdf, 3) + Mass(cdf, 4) + Mass(cdf, 6);
            int split = hasColumns ? shared + Mass(cdf, 2) + Mass(cdf, 7) : shared + Mass(cdf, 1) + Mass(cdf, 5);
            if (cdf.Length == 11)
            {
                split += Mass(cdf, hasColumns ? 9 : 8);
            }
            boundary[0] = (ushort)(Av1Cdf.Top - split);
            boundary[1] = Av1Cdf.Top;
            boundary[2] = 0;
        }

        private static int Mass(ReadOnlySpan<ushort> cdf, int symbol) => cdf[symbol] - cdf[symbol - 1];
    }
}
