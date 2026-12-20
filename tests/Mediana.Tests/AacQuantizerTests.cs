// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacQuantizerTests
    {
        [Fact]
        public void NonzeroBoundaryPreservesEveryTieAndItsAdjacentFloatingPointValues()
        {
            for (int scale = 0; scale <= 255; scale++)
            {
                double boundary = Math.Pow(2, (scale - 100) / 4.0) * 0.5;
                foreach (double value in new[] { boundary, -boundary, Math.BitIncrement(boundary), Math.BitDecrement(boundary) })
                {
                    foreach (int maximumScale in new[] { 0, scale, 255 })
                    {
                        int expected = -1;
                        for (int candidate = 0; candidate <= maximumScale; candidate++)
                        {
                            if (Math.Abs(value) > Math.Pow(2, (candidate - 100) / 4.0) * 0.5)
                            {
                                expected = candidate;
                            }
                        }
                        Assert.Equal(expected, AacBandZeroThreshold.Measure([0, value, 0], 0).CoarsestNonzeroScale(maximumScale));
                    }
                }
            }
            Assert.Equal(-1, AacBandZeroThreshold.Measure([0, -0d], 0).LastNonzeroScale);
            Assert.Equal(-1, AacBandZeroThreshold.Measure([double.Epsilon], 0).LastNonzeroScale);
            Assert.Equal(-1, AacBandZeroThreshold.Measure([1], 0).CoarsestNonzeroScale(-1));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(107.25)]
        public void CachedZeroBandErrorMatchesEverySilentQuantization(double normalization)
        {
            double[] spectrum = [0, -0.5, 3.25, -1.0625, 0.125, -0.000001];
            double[] powered = spectrum.Select(value => Math.Pow(Math.Abs(value), 0.75)).ToArray();
            int[] levels = new int[spectrum.Length];
            AacBandZeroThreshold band = AacBandZeroThreshold.Measure(spectrum, normalization);
            for (int scale = band.LastNonzeroScale + 1; scale <= AacQuantizer.MaximumScale; scale++)
            {
                double error = AacForwardQuantizer.Quantize(spectrum, powered, levels, scale);
                Assert.Equal(band.ZeroError, normalization == 0 ? error : error / normalization);
                Assert.All(levels, value => Assert.Equal(0, value));
            }
            _ = AacForwardQuantizer.Quantize(spectrum, powered, levels, band.LastNonzeroScale);
            Assert.Contains(levels, value => value != 0);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(100)]
        [InlineData(255)]
        public void EveryReconstructionDecisionBoundarySelectsTheClosestSignedMagnitude(int scale)
        {
            double factor = Math.Pow(2, 0.25 * (scale - 100));
            double[] spectrum = new double[4];
            double[] powered = new double[4];
            int[] quantized = new int[4];
            for (int value = 0; value < 8191; value++)
            {
                double lower = Math.Pow(value, 4.0 / 3) * factor;
                double upper = Math.Pow(value + 1, 4.0 / 3) * factor;
                double midpoint = (lower + upper) * 0.5;
                double margin = (upper - lower) * 0.0001;
                spectrum[0] = midpoint - margin;
                spectrum[1] = midpoint + margin;
                spectrum[2] = -spectrum[0];
                spectrum[3] = -spectrum[1];
                for (int index = 0; index < spectrum.Length; index++)
                {
                    powered[index] = Math.Pow(Math.Abs(spectrum[index]), 0.75);
                }
                double error = AacForwardQuantizer.Quantize(spectrum, powered, quantized, scale);
                Assert.Equal(new[] { value, value + 1, -value, -value - 1 }, quantized);
                double expected = 2 * Math.Pow(midpoint - margin - lower, 2) + 2 * Math.Pow(midpoint + margin - upper, 2);
                Assert.InRange(Math.Abs(error - expected), 0, expected * 1e-10 + double.Epsilon);
            }
        }

        [Fact]
        public void UnrepresentableMagnitudeCannotWrapIntoTheSpectralTuple()
        {
            double[] spectrum = [Math.Pow(8193, 4.0 / 3)];
            double[] powered = [8193];
            int[] quantized = new int[1];
            Assert.Equal(double.PositiveInfinity, AacForwardQuantizer.Quantize(spectrum, powered, quantized, 100));
        }

        [Fact]
        public void CoefficientPairsPreserveScalarErrorOrderAndPartialOutput()
        {
            double[] coefficients = [3.034, 0.000103, 0.501, -37.156, -0d, -0.50003, 95.327];
            double[] spectrum = new double[coefficients.Length];
            double[] powered = new double[coefficients.Length];
            int[] expected = new int[coefficients.Length];
            int[] actual = new int[coefficients.Length];
            for (int scale = 0; scale <= AacQuantizer.MaximumScale; scale++)
            {
                double gain = AacQuantizer.Gain(scale);
                for (int overflow = -1; overflow < spectrum.Length; overflow++)
                {
                    Array.Fill(expected, int.MinValue);
                    Array.Fill(actual, int.MinValue);
                    for (int bin = 0; bin < spectrum.Length; bin++)
                    {
                        spectrum[bin] = (bin == overflow ? -1_000_000 : coefficients[bin]) * gain;
                        powered[bin] = Math.Pow(Math.Abs(spectrum[bin]), 0.75);
                    }

                    double error = 0;
                    for (int bin = 0; bin < spectrum.Length; bin++)
                    {
                        error += AacForwardQuantizer.Quantize(spectrum.AsSpan(bin, 1), powered.AsSpan(bin, 1),
                            expected.AsSpan(bin, 1), scale);
                        if (double.IsPositiveInfinity(error))
                        {
                            break;
                        }
                    }

                    double groupedError = AacForwardQuantizer.Quantize(spectrum, powered, actual, scale);
                    Assert.Equal(BitConverter.DoubleToInt64Bits(error), BitConverter.DoubleToInt64Bits(groupedError));
                    Assert.Equal(expected, actual);
                }
            }
        }

        [Fact]
        public void AllDifferentialScaleSymbolsHaveTheExactNormativeLengthAndValue()
        {
            for (int difference = -60; difference <= 60; difference++)
            {
                byte[] encoded = new byte[8];
                AacBitWriter writer = new(encoded);
                AacHuffmanEncoder.WriteSymbol(ref writer, 0, difference + 60);
                Assert.Equal(AacHuffmanEncoder.CountSymbol(0, difference + 60), writer.Position);
                AacBitReader reader = new(encoded);
                Assert.Equal(difference, AacHuffman.ReadScaleFactor(ref reader));
            }
        }
    }
}
