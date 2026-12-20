// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacSbrPredictionTests
    {
        [Fact]
        public void ReconstructedBandsMatchIndependentTwoLagPredictionAcrossPatchAndNoiseBoundaries()
        {
            AacSbrHeader header = new(true, 5, 9, 0, 2, true, 2, 2, 2, true, false);
            AacSbrFrequencyTables tables = new();
            tables.Update(header, 48000);
            AacSbrPatches patches = new();
            patches.Update(tables, 48000);
            AacSbrChannelData data = new();
            AacBitReader bits = new([0b0000_1000]);
            data.Grid.Read(ref bits);
            Random random = new(739);
            Complex[] low = new Complex[40 * 32];
            for (int i = 0; i < low.Length; i++)
            {
                if ((i % 32) % 5 != 0)
                {
                    low[i] = new(random.NextDouble() - 0.5, random.NextDouble() - 0.5);
                }
            }
            Complex[] high = new Complex[40 * 64];
            Array.Fill(high, Complex.ImaginaryOne);
            double[] chirp = new double[5];
            for (int index = 0; index < tables.NoiseCount; index++)
            {
                data.InverseFiltering[index] = index % 3 + 1;
            }
            AacSbrHighFrequency.Generate(low, high, data, tables, patches, chirp, new int[5]);
            for (int noise = 0; noise < tables.NoiseCount; noise++)
            {
                for (int band = tables.Noise[noise]; band < tables.Noise[noise + 1]; band++)
                {
                    int source = patches.SourceBands[band];
                    Complex[] expected = source < 0 ? new Complex[32] : Predict(low, source, chirp[noise]);
                    Assert.Equal(Complex.ImaginaryOne, high[64 + band]);
                    Assert.Equal(Complex.ImaginaryOne, high[34 * 64 + band]);
                    for (int i = 0; i < expected.Length; i++)
                    {
                        Assert.InRange(Complex.Abs(expected[i] - high[(i + 2) * 64 + band]), 0, 1e-12);
                    }
                }
            }
        }

        private static Complex[] Predict(Complex[] input, int band, double gain)
        {
            Complex[] x = Enumerable.Range(0, 40).Select(slot => input[slot * 32 + band]).ToArray();
            Complex Correlation(int a, int b)
            {
                Complex sum = Complex.Zero;
                for (int slot = 2; slot < x.Length; slot++)
                {
                    sum += x[slot - a] * Complex.Conjugate(x[slot - b]);
                }
                return sum;
            }

            double r11 = Correlation(1, 1).Real;
            double r22 = Correlation(2, 2).Real;
            Complex r01 = Correlation(0, 1);
            Complex r12 = Correlation(1, 2);
            double determinant = r11 * r22 - r12.Magnitude * r12.Magnitude / 1.000001;
            Complex second = determinant == 0 ? Complex.Zero : (r01 * r12 - Correlation(0, 2) * r11) / determinant;
            Complex first = r11 == 0 ? Complex.Zero : -(r01 + second * Complex.Conjugate(r12)) / r11;
            return Enumerable.Range(2, 32).Select(slot =>
                x[slot] + gain * first * x[slot - 1] + gain * gain * second * x[slot - 2]).ToArray();
        }
    }
}
