// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacPsDecorrelatorTests
    {
        [Theory]
        [InlineData(20, 30)]
        [InlineData(34, 50)]
        public void DelaysWrapAndUpperBandResetPreservesLowerHistory(int parameters, int allpass)
        {
            int bands = AacPsBandMapping.Parameters(parameters).Length;
            Complex[] input = new Complex[bands];
            Complex[] output = new Complex[bands];
            Complex[] state = new Complex[AacPsDecorrelator.StateSamples];
            double[] transients = new double[3 * AacPsMixing.MaximumBands];
            for (int time = 0; time < 450; time++)
            {
                for (int band = 0; band < bands; band++)
                {
                    input[band] = new Complex(time + 1, band + 1);
                }
                Array.Clear(transients);
                AacPsDecorrelator.Process(input, output, state, transients, time % 420, parameters);
                for (int band = allpass; band < bands; band++)
                {
                    int delay = band < allpass + 12 ? 14 : 1;
                    Complex expected = time < delay ? Complex.Zero : new Complex(time + 1 - delay, band + 1);
                    Assert.Equal(expected, output[band]);
                }
            }

            Array.Clear(transients);
            Array.Clear(input);
            AacPsDecorrelator.Process(input, output, state.ToArray(), transients, 30, parameters);
            Complex[] resetOutput = new Complex[bands];
            for (int first = 0; first <= bands; first++)
            {
                Complex[] reset = state.ToArray();
                AacPsDecorrelator.ClearUpperBands(reset, first, parameters);
                AacPsDecorrelator.Process(input, resetOutput, reset, transients, 30, parameters);
                for (int band = 0; band < bands; band++)
                {
                    Assert.Equal(band < first ? output[band] : Complex.Zero, resetOutput[band]);
                }
            }
        }
    }
}
