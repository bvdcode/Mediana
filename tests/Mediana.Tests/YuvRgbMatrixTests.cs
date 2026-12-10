// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class YuvRgbMatrixTests
    {
        [Theory]
        [InlineData(8, ColorRange.Full)]
        [InlineData(8, ColorRange.Limited)]
        [InlineData(10, ColorRange.Full)]
        [InlineData(10, ColorRange.Limited)]
        [InlineData(16, ColorRange.Full)]
        [InlineData(16, ColorRange.Limited)]
        public void YCgCoReconstructsRgbCodeValuesBeforeApplyingRange(int bitDepth, ColorRange range)
        {
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(Color(MatrixCoefficients.YCgCo, range), bitDepth);
            int divisor = 1 << (bitDepth - 8);
            int center = 128 * divisor;
            (double red, double green, double blue) = matrix.Convert(110 * divisor, center - 10 * divisor, center + 60 * divisor);
            int black = range == ColorRange.Limited ? 16 * divisor : 0;
            int span = range == ColorRange.Limited ? 219 * divisor : (1 << bitDepth) - 1;
            Assert.Equal((180 * divisor - black) / (double)span, red, 12);
            Assert.Equal((100 * divisor - black) / (double)span, green, 12);
            Assert.Equal((60 * divisor - black) / (double)span, blue, 12);
        }

        [Theory]
        [InlineData(ColorRange.Full)]
        [InlineData(ColorRange.Limited)]
        public void YCgCoWithAnAdditionalChromaBitUsesReversibleLifting(ColorRange range)
        {
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(Color(MatrixCoefficients.YCgCo, range), 8, 9);
            (double red, double green, double blue) = matrix.Convert(61, 256 - 53, 256 - 67);
            int black = range == ColorRange.Limited ? 16 : 0;
            int span = range == ColorRange.Limited ? 219 : 255;
            Assert.Equal((55 - black) / (double)span, red, 12);
            Assert.Equal((35 - black) / (double)span, green, 12);
            Assert.Equal((122 - black) / (double)span, blue, 12);
        }

        [Theory]
        [InlineData(MatrixCoefficients.YCgCoRe, 10, ColorRange.Full)]
        [InlineData(MatrixCoefficients.YCgCoRe, 10, ColorRange.Limited)]
        [InlineData(MatrixCoefficients.YCgCoRo, 9, ColorRange.Full)]
        [InlineData(MatrixCoefficients.YCgCoRo, 9, ColorRange.Limited)]
        public void ReversibleYCgCoPreservesNegativeOddDifferences(MatrixCoefficients coding, int bitDepth, ColorRange range)
        {
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(Color(coding, range), bitDepth);
            int center = 1 << (bitDepth - 1);
            (double red, double green, double blue) = matrix.Convert(61, center - 53, center - 67);
            int black = range == ColorRange.Limited ? 16 : 0;
            int span = range == ColorRange.Limited ? 219 : 255;
            Assert.Equal((55 - black) / (double)span, red, 12);
            Assert.Equal((35 - black) / (double)span, green, 12);
            Assert.Equal((122 - black) / (double)span, blue, 12);
        }

        [Theory]
        [InlineData(MatrixCoefficients.YCgCoRe, 9)]
        [InlineData(MatrixCoefficients.YCgCoRo, 8)]
        public void LimitedReversibleYCgCoRequiresAtLeastEightDecodedRgbBits(MatrixCoefficients coding, int bitDepth) =>
            Assert.Throws<NotSupportedException>(() => YuvRgbMatrix.CreateForDecoding(Color(coding, ColorRange.Limited), bitDepth));

        [Theory]
        [InlineData(MatrixCoefficients.YCgCoRe, 63)]
        [InlineData(MatrixCoefficients.YCgCoRo, 127)]
        public void FullReversibleYCgCoUsesTheActualRgbCodeMaximum(MatrixCoefficients coding, int maximum)
        {
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(Color(coding, ColorRange.Full), 8);
            (double red, double green, double blue) = matrix.Convert(22, 108, 94);
            Assert.Equal(15d / maximum, red, 12);
            Assert.Equal(12d / maximum, green, 12);
            Assert.Equal(49d / maximum, blue, 12);
        }

        [Fact]
        public void Smpte2085InvertsBothColorDifferences()
        {
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(Color(MatrixCoefficients.Smpte2085, ColorRange.Limited), 10);
            (double x, double y, double z) = matrix.Convert(317, 408, 623);
            Assert.Equal(0.534241836594912, x, 12);
            Assert.Equal(0.2888127853881279, y, 12);
            Assert.Equal(0.05744159868196423, z, 12);
        }

        [Fact]
        public void DerivedMatrixUsesSourceChromaticitiesForLuminanceWeights()
        {
            VideoColorInfo color = Color(MatrixCoefficients.ChromaticityNonConstant, ColorRange.Limited) with { Primaries = ColorPrimaries.Bt2020 };
            YuvRgbMatrix matrix = YuvRgbMatrix.CreateForDecoding(color, 10);
            (double red, double green, double blue) = matrix.Convert(421, 477, 630);
            Assert.Equal(0.6017337443045176, red, 12);
            Assert.Equal(0.33871687633142794, green, 12);
            Assert.Equal(0.3340421931745504, blue, 12);
        }

        [Theory]
        [InlineData(MatrixCoefficients.YCgCo)]
        [InlineData(MatrixCoefficients.YCgCoRe)]
        [InlineData(MatrixCoefficients.YCgCoRo)]
        [InlineData(MatrixCoefficients.Smpte2085)]
        [InlineData(MatrixCoefficients.ChromaticityNonConstant)]
        public void DecodeOnlyMatricesRemainUnavailableForEncoding(MatrixCoefficients matrix) =>
            Assert.Throws<NotSupportedException>(() => YuvRgbMatrix.Create(matrix, ColorRange.Limited));

        private static VideoColorInfo Color(MatrixCoefficients matrix, ColorRange range) =>
            new(ColorPrimaries.Bt709, TransferFunction.Linear, matrix, range, ChromaLocation.Center);
    }
}
