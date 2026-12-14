// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264WeightedResidualTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void MatrixScalingMatchesWideArithmeticAcrossQuantizers(bool field, bool separateDc)
        {
            Random random = new(178119);
            int[] levels = new int[separateDc ? 15 : 16];
            byte[] matrix = new byte[16];
            int[] reference = new int[16];
            int[] actual = new int[16];
            const int depth = 14;
            for (int qp = 0; qp <= new H264Quantizer(depth).Maximum; qp++)
            {
                int limit = (1 << 18) >> (qp / 6);
                for (int index = 0; index < levels.Length; index++)
                {
                    for (int position = 0; position < matrix.Length; position++)
                    {
                        matrix[position] = (byte)random.Next(1, 256);
                    }
                    Array.Clear(levels);
                    levels[index] = index % 2 == 0 ? 17 : -23;
                    Compare(separateDc ? -379 : null);
                }
                Array.Fill(matrix, byte.MaxValue);
                for (int offset = -1; offset <= 1; offset++)
                {
                    for (int index = 0; index < levels.Length; index++)
                    {
                        levels[index] = index % 2 == 0 ? limit + offset : -limit - offset;
                    }
                    Compare(separateDc ? (1 << 27) + offset : null);
                    Compare(separateDc ? -(1 << 27) - offset : null);
                }

                void Compare(int? dc)
                {
                    H264InverseTransform.Residual4x4Wide(levels, qp, reference, dc, field, matrix);
                    H264InverseTransform.Residual4x4(levels, qp, actual, dc, depth, field, matrix);
                    Assert.Equal(reference, actual);
                }
            }
        }
    }
}
