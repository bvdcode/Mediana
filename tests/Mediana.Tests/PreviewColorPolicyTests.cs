// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Processing;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class PreviewColorPolicyTests
    {
        [Theory]
        [InlineData(480, ColorPrimaries.Smpte170M, MatrixCoefficients.Bt601)]
        [InlineData(576, ColorPrimaries.Bt470Bg, MatrixCoefficients.Bt601)]
        [InlineData(1080, ColorPrimaries.Bt709, MatrixCoefficients.Bt709)]
        public void SingleFieldUsesKnownFullFrameGeometryForMissingColorLabels(int height, ColorPrimaries primaries, MatrixCoefficients matrix)
        {
            VideoFormat format = new(720, height / 2, VideoPixelFormat.Yuv420P8, null, SampleAspectRatio.Square,
                null, VideoScanMode.TopField, height);
            VideoColorInfo resolved = SdrPreviewColorPolicy.Resolve(format);
            Assert.Equal(primaries, resolved.Primaries);
            Assert.Equal(matrix, resolved.Matrix);
        }

        [Fact]
        public void ADeclaredSdMatrixUsesFullFieldHeightToChooseItsMissingPrimaries()
        {
            VideoFormat format = new(720, 288, VideoPixelFormat.Yuv420P8, new(Matrix: MatrixCoefficients.Bt601),
                null, null, VideoScanMode.BottomField, 576);
            Assert.Equal(ColorPrimaries.Bt470Bg, SdrPreviewColorPolicy.Resolve(format).Primaries);
        }

        [Theory]
        [InlineData(640, 480, ColorPrimaries.Smpte170M, MatrixCoefficients.Bt601)]
        [InlineData(720, 480, ColorPrimaries.Smpte170M, MatrixCoefficients.Bt601)]
        [InlineData(720, 576, ColorPrimaries.Bt470Bg, MatrixCoefficients.Bt601)]
        [InlineData(1024, 576, ColorPrimaries.Bt470Bg, MatrixCoefficients.Bt601)]
        [InlineData(1280, 720, ColorPrimaries.Bt709, MatrixCoefficients.Bt709)]
        [InlineData(1920, 1080, ColorPrimaries.Bt709, MatrixCoefficients.Bt709)]
        public void MissingSdrLabelsUseDocumentedGeometryProfiles(int width, int height, ColorPrimaries primaries, MatrixCoefficients matrix)
        {
            VideoColorInfo declared = new(Range: ColorRange.Full, ChromaLocation: ChromaLocation.Center);
            VideoFormat format = new(width, height, VideoPixelFormat.Yuv420P8, declared, SampleAspectRatio.Square);
            VideoColorInfo resolved = SdrPreviewColorPolicy.Resolve(format);
            Assert.Equal(primaries, resolved.Primaries);
            Assert.Equal(TransferFunction.Bt709, resolved.Transfer);
            Assert.Equal(matrix, resolved.Matrix);
            Assert.Equal(declared.Range, resolved.Range);
            Assert.Equal(declared.ChromaLocation, resolved.ChromaLocation);
            Assert.Same(declared, format.Color);
        }

        [Theory]
        [InlineData(MatrixCoefficients.Bt709, ColorPrimaries.Bt709)]
        [InlineData(MatrixCoefficients.Bt601, ColorPrimaries.Smpte170M)]
        [InlineData(MatrixCoefficients.Bt2020NonConstant, ColorPrimaries.Bt2020)]
        public void DeclaredMatrixDeterminesMissingPrimariesBeforeResolution(MatrixCoefficients matrix, ColorPrimaries primaries)
        {
            VideoColorInfo declared = new(Matrix: matrix, Transfer: TransferFunction.Gamma22);
            VideoColorInfo resolved = SdrPreviewColorPolicy.Resolve(new VideoFormat(96, 64, VideoPixelFormat.Yuv420P8, declared));
            Assert.Equal(primaries, resolved.Primaries);
            Assert.Equal(matrix, resolved.Matrix);
            Assert.Equal(TransferFunction.Gamma22, resolved.Transfer);
        }

        [Theory]
        [InlineData(ColorPrimaries.Bt709, MatrixCoefficients.Bt709)]
        [InlineData(ColorPrimaries.Bt470Bg, MatrixCoefficients.Bt601)]
        [InlineData(ColorPrimaries.Smpte170M, MatrixCoefficients.Bt601)]
        [InlineData(ColorPrimaries.Bt2020, MatrixCoefficients.Bt2020NonConstant)]
        public void DeclaredPrimariesDetermineMissingMatrixBeforeResolution(ColorPrimaries primaries, MatrixCoefficients matrix)
        {
            VideoColorInfo declared = new(Primaries: primaries, Transfer: TransferFunction.Gamma22);
            VideoColorInfo resolved = SdrPreviewColorPolicy.Resolve(new VideoFormat(1920, 1080, VideoPixelFormat.Yuv420P8, declared));
            Assert.Equal(primaries, resolved.Primaries);
            Assert.Equal(matrix, resolved.Matrix);
            Assert.Equal(TransferFunction.Gamma22, resolved.Transfer);
        }

        [Fact]
        public void CompleteAndUnsupportedDeclarationsAreNeverReplaced()
        {
            VideoColorInfo declared = new(ColorPrimaries.DciP3, TransferFunction.Gamma22, MatrixCoefficients.YCgCo, ColorRange.Full, ChromaLocation.Center);
            Assert.Same(declared, SdrPreviewColorPolicy.Resolve(new VideoFormat(96, 64, VideoPixelFormat.Yuv420P8, declared)));
            VideoColorInfo partial = declared with { Transfer = TransferFunction.Unspecified };
            VideoColorInfo resolved = SdrPreviewColorPolicy.Resolve(new VideoFormat(96, 64, VideoPixelFormat.Yuv420P8, partial));
            Assert.Equal(declared.Primaries, resolved.Primaries);
            Assert.Equal(declared.Matrix, resolved.Matrix);
            Assert.Equal(declared.Range, resolved.Range);
        }

        [Theory]
        [InlineData(8)]
        [InlineData(10)]
        [InlineData(12)]
        public void MissingPlanarChromaUsesLeftWithoutReplacingDeclaredColor(int bitDepth)
        {
            VideoColorInfo declared = new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709, ColorRange.Full);
            VideoFormat format = new(96, 64, new PlanarVideoPixelFormat("yuv", PlanarColorModel.Yuv, bitDepth, 2, 2), declared);
            List<string> warnings = [];
            VideoColorInfo resolved = VideoColorPolicy.Resolve(format, SdrPreviewColorPolicy.Resolve, warnings.Add);
            Assert.Equal(declared with { ChromaLocation = ChromaLocation.Left }, resolved);
            Assert.Same(declared, format.Color);
            string warning = Assert.Single(warnings);
            Assert.Contains("(chroma location)", warning, StringComparison.Ordinal);
            Assert.Contains("chroma location Left", warning, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(ChromaLocation.Left)]
        [InlineData(ChromaLocation.Center)]
        [InlineData(ChromaLocation.TopLeft)]
        [InlineData(ChromaLocation.Top)]
        [InlineData(ChromaLocation.BottomLeft)]
        [InlineData(ChromaLocation.Bottom)]
        public void DeclaredChromaLocationNeverProducesAnAssumptionWarning(ChromaLocation location)
        {
            VideoColorInfo declared = new(ColorPrimaries.Bt709, TransferFunction.Bt709, MatrixCoefficients.Bt709,
                ColorRange.Limited, location);
            List<string> warnings = [];
            Assert.Same(declared, VideoColorPolicy.Resolve(new(96, 64, VideoPixelFormat.Yuv420P8, declared),
                SdrPreviewColorPolicy.Resolve, warnings.Add));
            Assert.Empty(warnings);
        }

        [Fact]
        public void RgbDoesNotReceiveAChromaInterpretation()
        {
            VideoFormat format = new(96, 64, VideoPixelFormat.Rgba32, VideoColorInfo.Srgb);
            Assert.Same(VideoColorInfo.Srgb, SdrPreviewColorPolicy.Resolve(format));
        }

        [Theory]
        [InlineData(8)]
        [InlineData(10)]
        [InlineData(12)]
        public void MissingPlanarRgbColorimetryUsesRgbDefaultsWithoutChromaSiting(int bitDepth)
        {
            VideoFormat format = new(96, 64, new PlanarVideoPixelFormat("gbr", PlanarColorModel.Gbr, bitDepth),
                new VideoColorInfo(Range: ColorRange.Full));
            Assert.Equal(VideoColorInfo.Srgb, VideoColorPolicy.ResolveForEncoding(format));
        }

        [Theory]
        [InlineData(TransferFunction.Pq)]
        [InlineData(TransferFunction.Hlg)]
        public void NativeYuvEncodingPreservesHdrWithoutApplyingAnSdrPreviewPolicy(TransferFunction transfer)
        {
            VideoColorInfo declared = new(ColorPrimaries.Bt2020, transfer, MatrixCoefficients.Bt2020NonConstant);
            VideoColorInfo resolved = VideoColorPolicy.ResolveForEncoding(new(1920, 1080, VideoPixelFormat.Yuv420P10, declared));
            Assert.Equal(declared with { Range = ColorRange.Limited, ChromaLocation = ChromaLocation.Left }, resolved);
        }

        [Fact]
        public void NativeYuvEncodingDoesNotInventColorimetryNeededOnlyForRgbConversion()
        {
            VideoColorInfo declared = new();
            List<string> warnings = [];
            VideoColorInfo resolved = VideoColorPolicy.Resolve(new(96, 64, VideoPixelFormat.Yuv420P8, declared),
                VideoColorPolicy.ResolveForEncoding, warnings.Add);
            Assert.Equal(declared with { Range = ColorRange.Limited, ChromaLocation = ChromaLocation.Left }, resolved);
            Assert.Contains("range", Assert.Single(warnings), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(TransferFunction.Pq)]
        [InlineData(TransferFunction.Hlg)]
        public void HdrIsNeverInterpretedAsSdr(TransferFunction transfer)
        {
            VideoFormat format = new(96, 64, VideoPixelFormat.Yuv420P8, new(Transfer: transfer));
            NotSupportedException error = Assert.Throws<NotSupportedException>(() => SdrPreviewColorPolicy.Resolve(format));
            Assert.Contains("tone mapping", error.Message, StringComparison.Ordinal);
        }
    }
}
