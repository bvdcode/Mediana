// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class RgbPrimariesTests
    {
        [Theory]
        [InlineData(ColorPrimaries.Bt709, 0.25, 0.5, 0.75)]
        [InlineData(ColorPrimaries.Bt470M, 0.107810303381907, 0.524044382938597, 0.774635809268631)]
        [InlineData(ColorPrimaries.Bt470Bg, 0.238989197809291, 0.5, 0.747051655428999)]
        [InlineData(ColorPrimaries.Smpte170M, 0.267683628898413, 0.499665672803993, 0.751903237386527)]
        [InlineData(ColorPrimaries.Film, 0.161710809059040, 0.507162627389334, 0.776160766640480)]
        [InlineData(ColorPrimaries.Bt2020, 0.0666647836429202, 0.529050262979305, 0.784220106179454)]
        [InlineData(ColorPrimaries.Xyz, -0.406712888440150, 0.758821619438092, 0.771843404086776)]
        [InlineData(ColorPrimaries.DciP3, 0.209982391418585, 0.509358054995418, 0.778669587641384)]
        [InlineData(ColorPrimaries.DisplayP3, 0.19376495592986, 0.510514238677422, 0.779477788682825)]
        [InlineData(ColorPrimaries.Ebu3213, 0.244010654124276, 0.503296244328963, 0.751245346422523)]
        public void LinearColorVectorsMatchRationalChromaticityCalculationsAndPreserveWhite(ColorPrimaries primaries,
            double expectedRed, double expectedGreen, double expectedBlue)
        {
            RgbMatrix matrix = RgbPrimariesTransform.ToSrgb(primaries);
            (double red, double green, double blue) = matrix.Transform(0.25, 0.5, 0.75);
            Assert.Equal(expectedRed, red, 12);
            Assert.Equal(expectedGreen, green, 12);
            Assert.Equal(expectedBlue, blue, 12);
            (double whiteRed, double whiteGreen, double whiteBlue) = matrix.Transform(1, 1, 1);
            Assert.Equal(1, whiteRed, 12);
            Assert.Equal(1, whiteGreen, 12);
            Assert.Equal(1, whiteBlue, 12);
            Assert.Equal((0.0, 0.0, 0.0), matrix.Transform(0, 0, 0));
        }

        [Theory]
        [InlineData(ColorPrimaries.Bt709, 0.212639005871510, 0.715168678767756, 0.0721923153607337)]
        [InlineData(ColorPrimaries.Bt470M, 0.298966618124790, 0.586421210132983, 0.114612171742227)]
        [InlineData(ColorPrimaries.Film, 0.253585363433735, 0.678335775696973, 0.0680788608692926)]
        [InlineData(ColorPrimaries.Xyz, 0, 1, 0)]
        [InlineData(ColorPrimaries.DciP3, 0.209491677912731, 0.721595254161044, 0.0689130679262258)]
        public void DerivedLumaWeightsUseSourceWhite(ColorPrimaries primaries,
            double expectedRed, double expectedGreen, double expectedBlue)
        {
            (double red, double green, double blue) = RgbPrimariesTransform.GetLumaWeights(primaries);
            Assert.Equal(expectedRed, red, 12);
            Assert.Equal(expectedGreen, green, 12);
            Assert.Equal(expectedBlue, blue, 12);
        }

        [Fact]
        public void RejectsUnspecifiedAndInvalidPrimaries()
        {
            Assert.Throws<NotSupportedException>(() => RgbPrimariesTransform.ToSrgb(ColorPrimaries.Unspecified));
            Assert.Throws<NotSupportedException>(() => RgbPrimariesTransform.GetLumaWeights(ColorPrimaries.Unspecified));
            Assert.Throws<ArgumentOutOfRangeException>(() => RgbPrimariesTransform.ToSrgb((ColorPrimaries)int.MaxValue));
        }
    }
}
