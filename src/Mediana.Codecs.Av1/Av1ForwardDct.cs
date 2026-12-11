// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal static class Av1ForwardDct
    {
        private const int CosPiOverFour = 2896;
        private const int CosPiOverEight = 3784;
        private const int CosThreePiOverEight = 1567;
        private const int CosPiOverSixteen = 4017;
        private const int CosThreePiOverSixteen = 3406;
        private const int CosFivePiOverSixteen = 2276;
        private const int CosSevenPiOverSixteen = 799;

        internal static void Transform(Span<int> block, int side)
        {
            // Retain two fractional bits between passes. The inverse AV1 transform
            // consumes coefficients with eight times the orthonormal DCT scale.
            for (int y = 0; y < side; y++)
            {
                Apply(block.Slice(y * side, side), 10);
            }
            Span<int> column = stackalloc int[8];
            int shift = side == 4 ? 12 : 13;
            for (int x = 0; x < side; x++)
            {
                for (int y = 0; y < side; y++) { column[y] = block[y * side + x]; }
                Apply(column[..side], shift);
                for (int y = 0; y < side; y++) { block[y * side + x] = column[y]; }
            }
        }

        private static void Apply(Span<int> samples, int shift)
        {
            if (samples.Length == 4)
            {
                int s0 = samples[0] + samples[3];
                int s1 = samples[1] + samples[2];
                int d0 = samples[0] - samples[3];
                int d1 = samples[1] - samples[2];
                samples[0] = Round(CosPiOverFour * (s0 + s1), shift);
                samples[1] = Round(CosPiOverEight * d0 + CosThreePiOverEight * d1, shift);
                samples[2] = Round(CosPiOverFour * (s0 - s1), shift);
                samples[3] = Round(CosThreePiOverEight * d0 - CosPiOverEight * d1, shift);
                return;
            }

            int a = samples[0] + samples[7];
            int b = samples[1] + samples[6];
            int c = samples[2] + samples[5];
            int d = samples[3] + samples[4];
            int p = samples[0] - samples[7];
            int q = samples[1] - samples[6];
            int r = samples[2] - samples[5];
            int s = samples[3] - samples[4];
            samples[0] = Round(CosPiOverFour * (a + b + c + d), shift);
            samples[2] = Round(CosPiOverEight * (a - d) + CosThreePiOverEight * (b - c), shift);
            samples[4] = Round(CosPiOverFour * (a - b - c + d), shift);
            samples[6] = Round(CosThreePiOverEight * (a - d) - CosPiOverEight * (b - c), shift);
            samples[1] = Round(CosPiOverSixteen * p + CosThreePiOverSixteen * q + CosFivePiOverSixteen * r + CosSevenPiOverSixteen * s, shift);
            samples[3] = Round(CosThreePiOverSixteen * p - CosSevenPiOverSixteen * q - CosPiOverSixteen * r - CosFivePiOverSixteen * s, shift);
            samples[5] = Round(CosFivePiOverSixteen * p - CosPiOverSixteen * q + CosSevenPiOverSixteen * r + CosThreePiOverSixteen * s, shift);
            samples[7] = Round(CosSevenPiOverSixteen * p - CosFivePiOverSixteen * q + CosThreePiOverSixteen * r - CosPiOverSixteen * s, shift);
        }

        private static int Round(int value, int shift) => (value + (1 << (shift - 1))) >> shift;
    }
}
