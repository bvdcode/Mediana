// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics.X86;
using Mediana.Codecs.Vp8;

namespace Mediana.Tests
{
    public class Vp8TransformTests
    {
        [Fact]
        public void PairedTransformMatchesScalarAtEveryQuantizer()
        {
            if (!Avx2.IsSupported)
            {
                return;
            }
            const int count = Vp8Residual.SampleCount;
            byte[] source = new byte[count];
            byte[] prediction = new byte[count];
            short[] scalar = new short[count];
            short[] paired = new short[count];
            int[] coefficients = new int[count];
            int[] reconstructed = new int[count];
            int[] dc = new int[16];
            int[] actualDc = new int[16];
            Random random = new(609);
            for (int q = 0; q < 128; q++)
            {
                for (int trial = 0; trial < 8; trial++)
                {
                    random.NextBytes(source);
                    random.NextBytes(prediction);
                    int stepDc = Vp8ProbabilityTables.DcQuantizers[q];
                    int stepAc = Vp8ProbabilityTables.AcQuantizers[q];
                    Vp8Residual.Quantize(source, prediction, scalar, coefficients, dc, stepDc, stepAc);
                    Vp8PairedTransform.Quantize(source, prediction, paired, reconstructed, actualDc, stepDc, stepAc);
                    Assert.Equal(dc, actualDc);
                    Assert.Equal(scalar, paired);
                    Assert.Equal(coefficients, reconstructed);
                }
            }
        }
    }
}
