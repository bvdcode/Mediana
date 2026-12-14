// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Jpeg;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegTransform
    {
        private static readonly double[] Values = CreateBasis();
        internal static ReadOnlySpan<double> Basis => Values;
        internal static ReadOnlySpan<byte> Zigzag => JpegStandardTables.Zigzag;

        private static double[] CreateBasis()
        {
            double[] values = new double[64];
            for (int x = 0; x < 8; x++)
            {
                for (int frequency = 0; frequency < 8; frequency++)
                {
                    double scale = frequency == 0 ? Math.Sqrt(0.5) : 1;
                    values[x * 8 + frequency] = scale * Math.Cos((2 * x + 1) * frequency * Math.PI / 16) / 2;
                }
            }
            return values;
        }
    }
}
