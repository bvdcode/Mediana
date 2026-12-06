// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly struct SdrRgbTransform : IRgbPixelTransform
    {
        private readonly RgbMatrix matrix;
        private readonly TransferFunction transfer;

        public SdrRgbTransform(ColorPrimaries primaries, TransferFunction transfer) : this(RgbPrimariesTransform.ToSrgb(primaries), transfer) { }

        internal SdrRgbTransform(RgbMatrix matrix, TransferFunction transfer)
        {
            SdrTransfer.Decode(0, transfer);
            this.matrix = matrix;
            this.transfer = transfer;
        }

        public void WritePixel(Span<byte> destination, ReadOnlySpan<byte> source) =>
            Write(destination, source[0] / 255.0, source[1] / 255.0, source[2] / 255.0, source[3]);

        public void Write(Span<byte> destination, double red, double green, double blue, byte alpha) =>
            WriteLinear(destination, SdrTransfer.Decode(red, transfer), SdrTransfer.Decode(green, transfer), SdrTransfer.Decode(blue, transfer), alpha);

        public void WriteLinear(Span<byte> destination, double red, double green, double blue, byte alpha)
        {
            (double r, double g, double b) = matrix.Transform(red, green, blue);
            destination[0] = SdrTransfer.EncodeSrgb(r);
            destination[1] = SdrTransfer.EncodeSrgb(g);
            destination[2] = SdrTransfer.EncodeSrgb(b);
            destination[3] = alpha;
        }
    }
}
