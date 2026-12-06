// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class SdrTransferTests
    {
        [Theory]
        [InlineData(TransferFunction.Log100, 0, 0.01)]
        [InlineData(TransferFunction.Log100, 0.5, 0.1)]
        [InlineData(TransferFunction.Log316, 0, 0.0031622776601684)]
        [InlineData(TransferFunction.Log316, 0.5, 0.0562341325190349)]
        [InlineData(TransferFunction.Log316, 1, 1)]
        [InlineData(TransferFunction.Iec61966_2_4, -0.5, -0.2597194371011784)]
        [InlineData(TransferFunction.Iec61966_2_4, -0.04, -0.0088888888888889)]
        [InlineData(TransferFunction.Iec61966_2_4, 0.0813, 0.0180666691227973)]
        [InlineData(TransferFunction.Iec61966_2_4, 1.1, 1.2134615584314471)]
        [InlineData(TransferFunction.Bt1361Extended, -0.25, -0.25)]
        [InlineData(TransferFunction.Bt1361Extended, -0.0202, -0.0044888888888889)]
        [InlineData(TransferFunction.Bt1361Extended, -0.0204, -0.0045333573227523)]
        [InlineData(TransferFunction.Bt1361Extended, 1.1, 1.2134615584314471)]
        [InlineData(TransferFunction.Smpte428, 0, 0)]
        [InlineData(TransferFunction.Smpte428, 0.5, 0.1799547637686887)]
        [InlineData(TransferFunction.Smpte428, 1, 1.0910416666666667)]
        public void DecodesH273ReferenceSamples(TransferFunction transfer, double encoded, double expected)
        {
            Assert.Equal(expected, SdrTransfer.Decode(encoded, transfer), 12);
        }

        [Theory]
        [InlineData(TransferFunction.Bt709, 0.02, 0.0897539526917178)]
        [InlineData(TransferFunction.Bt709Oetf, 0.18, 0.4088481088912235)]
        [InlineData(TransferFunction.Smpte240M, 0.02, 0.08)]
        [InlineData(TransferFunction.Smpte240M, 0.18, 0.4022469730671088)]
        [InlineData(TransferFunction.Srgb, 0.18, 0.4613506568033651)]
        [InlineData(TransferFunction.Gamma22, 0.217637640824031, 0.5)]
        [InlineData(TransferFunction.Gamma28, 0.143587294374629, 0.5)]
        [InlineData(TransferFunction.Linear, 0.18, 0.18)]
        [InlineData(TransferFunction.Log100, 0.1, 0.5)]
        [InlineData(TransferFunction.Log316, 0.0562341325190349, 0.5)]
        [InlineData(TransferFunction.Iec61966_2_4, -0.2597194371011784, -0.5)]
        [InlineData(TransferFunction.Bt1361Extended, -0.0045333573227523, -0.0204)]
        [InlineData(TransferFunction.Smpte428, 1, 0.9670426753179335)]
        public void SignalCurveRoundTripsReferenceValues(TransferFunction transfer, double linear, double encoded)
        {
            SdrSignalTransfer signal = new(transfer);

            Assert.Equal(encoded, signal.Encode(linear), 12);
            Assert.Equal(linear, signal.Decode(encoded), 12);
        }

        [Fact]
        public void SignedSrgbSignalCarriesNegativeComponents()
        {
            SdrSignalTransfer signed = new(TransferFunction.Srgb, signedSrgb: true);
            SdrSignalTransfer nominal = new(TransferFunction.Srgb);

            Assert.Equal(-0.4613506568033651, signed.Encode(-0.18), 12);
            Assert.Equal(-0.18, signed.Decode(-0.4613506568033651), 12);
            Assert.Equal(0, nominal.Encode(-0.18));
            Assert.Equal(0, nominal.Decode(-0.4613506568033651));
        }

        [Fact]
        public void NegativeExtendedComponentContributesToGamutConversion()
        {
            RgbMatrix matrix = new(1, 1, 0, 0, 1, 0, 0, 0, 1);
            SdrRgbTransform transform = new(matrix, TransferFunction.Iec61966_2_4);
            Span<byte> pixel = stackalloc byte[4];

            transform.Write(pixel, -0.5, 0.5, 0, 255);

            Assert.Equal(new byte[] { 0, 139, 0, 255 }, pixel.ToArray());
        }

        [Theory]
        [InlineData(TransferFunction.Unspecified)]
        [InlineData(TransferFunction.Pq)]
        [InlineData(TransferFunction.Hlg)]
        public void RequiresExplicitTransferAndSdrOutputPolicy(TransferFunction transfer)
        {
            Assert.Throws<NotSupportedException>(() => SdrTransfer.Decode(0.5, transfer));
        }
    }
}
