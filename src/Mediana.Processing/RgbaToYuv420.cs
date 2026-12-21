// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    /// <summary>Converts opaque packed RGB or planar integer GBR to YUV420P8, averaging each chroma cell before rounding.
    /// Uses fixed-point matrix coefficients and one output allocation. Borrows input and allocator.
    /// RGB primaries/transfer are preserved; the caller explicitly selects the output matrix and range.</summary>
    public class RgbaToYuv420
    {
        private const int Precision = 16;
        private const int Unit = 1 << Precision;
        private readonly RgbBytePacking packing;
        private readonly bool planarRgb;
        private readonly VideoAlpha alpha;
        private readonly bool planarAlpha;
        private readonly bool canComposite;
        private readonly int backgroundRed, backgroundGreen, backgroundBlue;
        private readonly int sourceBytes, sourceMaximum;
        private readonly VideoFrameConversion conversion;
        private readonly int redY, greenY, blueY, offsetY;
        private readonly int redCb, greenCb, blueCb, redCr, greenCr, blueCr;

        public RgbaToYuv420(VideoFormat inputFormat, RgbVideoConversionOptions options, MediaBufferAllocator allocator)
            : this(inputFormat, options, allocator, null)
        {
        }

        internal RgbaToYuv420(VideoFormat inputFormat, RgbVideoConversionOptions options, MediaBufferAllocator allocator,
            VideoBackgroundColor? background)
        {
            ArgumentNullException.ThrowIfNull(inputFormat);
            VideoScanGeometry.RequireProgressive(inputFormat);
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(allocator);
            VideoColorInfo color = inputFormat.GetColorInterpretation();
            PlanarVideoPixelFormat? planar = inputFormat.PixelFormat as PlanarVideoPixelFormat;
            planarAlpha = planar is { AlphaBitDepth: > 0 };
            if (planarAlpha && background is null)
            {
                throw new NotSupportedException("RGB video conversion requires explicit alpha compositing before conversion.");
            }
            planarRgb = planar?.ColorModel == PlanarColorModel.Gbr;
            sourceBytes = planarRgb && planar!.BitDepth > 8 ? 2 : 1;
            sourceMaximum = planarRgb ? (1 << planar!.BitDepth) - 1 : 255;
            alpha = new(planarAlpha ? planar!.AlphaBitDepth : 8);
            if (background is VideoBackgroundColor colorKey)
            {
                canComposite = true;
                backgroundRed = (colorKey.Red * sourceMaximum + 127) / 255;
                backgroundGreen = (colorKey.Green * sourceMaximum + 127) / 255;
                backgroundBlue = (colorKey.Blue * sourceMaximum + 127) / 255;
            }
            bool packed = RgbBytePacking.TryGetLayout(inputFormat.PixelFormat, out PackedRgbLayout layout);
            if ((!packed && !planarRgb) || color.Matrix != MatrixCoefficients.Rgb ||
                color.Range != ColorRange.Full || color.ChromaLocation != ChromaLocation.Unspecified)
            {
                throw new NotSupportedException("RGB video conversion requires full-range packed RGB or planar GBR with an RGB matrix.");
            }
            if (packed)
            {
                packing = RgbBytePacking.Create(layout);
            }
            YuvRgbMatrix matrix = YuvRgbMatrix.Create(options.Matrix, options.Range);
            OutputFormat = new(inputFormat.Width, inputFormat.Height, VideoPixelFormat.Yuv420P8,
                color with { Matrix = options.Matrix, Range = options.Range, ChromaLocation = ChromaLocation.Center },
                inputFormat.SampleAspectRatio);
            conversion = new(inputFormat, OutputFormat, allocator, Convert);
            redY = Coefficient(matrix.RedWeight * matrix.LumaScale / sourceMaximum);
            blueY = Coefficient(matrix.BlueWeight * matrix.LumaScale / sourceMaximum);
            greenY = Coefficient(matrix.LumaScale / sourceMaximum) - redY - blueY;
            offsetY = Coefficient(matrix.LumaOffset);
            redCb = Coefficient(-matrix.RedWeight * matrix.ChromaScale / (2d * sourceMaximum * (1 - matrix.BlueWeight)));
            blueCb = Coefficient(matrix.ChromaScale / (2d * sourceMaximum));
            greenCb = -redCb - blueCb;
            redCr = Coefficient(matrix.ChromaScale / (2d * sourceMaximum));
            blueCr = Coefficient(-matrix.BlueWeight * matrix.ChromaScale / (2d * sourceMaximum * (1 - matrix.RedWeight)));
            greenCr = -redCr - blueCr;
        }

        public VideoFormat OutputFormat { get; }

        public VideoFrame Apply(VideoFrame input, CancellationToken cancellationToken = default) =>
            conversion.Apply(input, cancellationToken);

        /// <summary>Writes tightly packed Y, Cb and Cr planes into separate caller-owned storage.</summary>
        public void Write(VideoFrame input, Span<byte> destination, CancellationToken cancellationToken = default) =>
            conversion.Write(input, destination, cancellationToken);

        private void Convert(VideoFrame input, Span<byte> output, PlaneLayout[] planes, CancellationToken token)
        {
            int width = input.Format.Width;
            int height = input.Format.Height;
            for (int top = 0; top < height; top += 2)
            {
                token.ThrowIfCancellationRequested();
                int bottom = Math.Min(top + 1, height - 1);
                ReadOnlySpan<byte> first = input.GetRow(0, top);
                ReadOnlySpan<byte> second = input.GetRow(0, bottom);
                Span<byte> y0 = output.Slice(top * width, width);
                Span<byte> y1 = output.Slice(bottom * width, width);
                int offset = top / 2 * planes[1].Stride;
                Span<byte> cb = output.Slice(planes[1].Offset + offset, planes[1].Stride);
                Span<byte> cr = output.Slice(planes[2].Offset + offset, planes[2].Stride);
                int left = 0;
                if (!planarRgb && Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
                {
                    left = WritePacked(first, second, y0, y1, cb, cr, token);
                }
                if (left == width) { continue; }
                ReadOnlySpan<byte> b0 = default, r0 = default, b1 = default, r1 = default;
                if (planarRgb)
                {
                    b0 = input.GetRow(1, top);
                    b1 = input.GetRow(1, bottom);
                    r0 = input.GetRow(2, top);
                    r1 = input.GetRow(2, bottom);
                }
                ReadOnlySpan<byte> a0 = planarAlpha ? input.GetRow(3, top) : default;
                ReadOnlySpan<byte> a1 = planarAlpha ? input.GetRow(3, bottom) : default;
                for (; left < width; left += 2)
                {
                    if ((left & 1023) == 0) { token.ThrowIfCancellationRequested(); }
                    int right = Math.Min(left + 1, width - 1);
                    int red = 0, green = 0, blue = 0;
                    y0[left] = Accumulate(first, r0, b0, a0, left, ref red, ref green, ref blue);
                    y0[right] = Accumulate(first, r0, b0, a0, right, ref red, ref green, ref blue);
                    y1[left] = Accumulate(second, r1, b1, a1, left, ref red, ref green, ref blue);
                    y1[right] = Accumulate(second, r1, b1, a1, right, ref red, ref green, ref blue);
                    const int Center = 128 << (Precision + 2);
                    cb[left / 2] = Quantize(red * redCb + green * greenCb + blue * blueCb + Center, Precision + 2);
                    cr[left / 2] = Quantize(red * redCr + green * greenCr + blue * blueCr + Center, Precision + 2);
                }
            }
        }

        private byte Accumulate(ReadOnlySpan<byte> row, ReadOnlySpan<byte> redRow, ReadOnlySpan<byte> blueRow,
            ReadOnlySpan<byte> alphaRow, int x, ref int red, ref int green, ref int blue)
        {
            int r, g, b, coverage;
            if (planarRgb)
            {
                r = Sample(redRow, x);
                g = Sample(row, x);
                b = Sample(blueRow, x);
                coverage = planarAlpha ? alpha.Read(alphaRow, x) : alpha.Maximum;
            }
            else
            {
                packing.Read(row[(x * packing.Bytes)..], out byte pr, out byte pg, out byte pb, out byte opacity);
                coverage = opacity;
                r = pr;
                g = pg;
                b = pb;
            }
            if (coverage != alpha.Maximum)
            {
                if (!canComposite) { RejectTransparency(); }
                r = VideoBackgroundColor.Blend(r, backgroundRed, coverage, alpha.Maximum);
                g = VideoBackgroundColor.Blend(g, backgroundGreen, coverage, alpha.Maximum);
                b = VideoBackgroundColor.Blend(b, backgroundBlue, coverage, alpha.Maximum);
            }
            red += r;
            green += g;
            blue += b;
            return Quantize(r * redY + g * greenY + b * blueY + offsetY, Precision);
        }

        private int WritePacked(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Span<byte> y0, Span<byte> y1,
            Span<byte> cb, Span<byte> cr, CancellationToken token)
        {
            const int ChromaShift = Precision + 2;
            Vector128<int> rc = Vector128.Create(redCb, redCb, redCr, redCr);
            Vector128<int> gc = Vector128.Create(greenCb, greenCb, greenCr, greenCr);
            Vector128<int> bc = Vector128.Create(blueCb, blueCb, blueCr, blueCr);
            Vector128<int> center = Vector128.Create((128 << ChromaShift) + (1 << (ChromaShift - 1)));
            int x = 0;
            for (int i = 0; i <= first.Length - 16; i += 4 * packing.Bytes, x += 4)
            {
                if ((x & 1023) == 0) { token.ThrowIfCancellationRequested(); }
                Vector128<int> a = packing.ReadFour(first[i..]).AsInt32();
                Vector128<int> b = packing.ReadFour(second[i..]).AsInt32();
                if (!Vector128.EqualsAll((a & b) >>> 24, Vector128.Create(255)))
                {
                    if (!canComposite) { RejectTransparency(); }
                    a = Composite(a);
                    b = Composite(b);
                }
                Vector128<int> r0 = a & Vector128.Create(255), r1 = b & Vector128.Create(255);
                Vector128<int> g0 = (a >>> 8) & Vector128.Create(255), g1 = (b >>> 8) & Vector128.Create(255);
                Vector128<int> b0 = (a >>> 16) & Vector128.Create(255), b1 = (b >>> 16) & Vector128.Create(255);
                uint top = Luma(r0, g0, b0);
                uint bottom = Luma(r1, g1, b1);
                MemoryMarshal.Write(y0[x..], in top);
                MemoryMarshal.Write(y1[x..], in bottom);
                Vector128<int> chroma = CellSums(r0 + r1) * rc + CellSums(g0 + g1) * gc + CellSums(b0 + b1) * bc;
                uint samples = Pack((chroma + center) >> ChromaShift);
                ushort u = (ushort)samples, v = (ushort)(samples >> 16);
                MemoryMarshal.Write(cb[(x / 2)..], in u);
                MemoryMarshal.Write(cr[(x / 2)..], in v);
            }
            return x;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint Luma(Vector128<int> r, Vector128<int> g, Vector128<int> b) =>
            Pack((r * redY + g * greenY + b * blueY + Vector128.Create(offsetY + Unit / 2)) >> Precision);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> CellSums(Vector128<int> channels) =>
            Vector128.Shuffle(channels, Vector128.Create(0, 2, 0, 2)) + Vector128.Shuffle(channels, Vector128.Create(1, 3, 1, 3));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Pack(Vector128<int> samples)
        {
            Vector128<byte> clipped = Vector128.Clamp(samples, Vector128<int>.Zero, Vector128.Create(255)).AsByte();
            return Vector128.Shuffle(clipped, Vector128.Create((byte)0, 4, 8, 12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)).AsUInt32().ToScalar();
        }

        private Vector128<int> Composite(Vector128<int> pixels)
        {
            Vector128<int> mask = Vector128.Create(255);
            Vector128<int> coverage = pixels >>> 24;
            Vector128<int> inverse = mask - coverage;
            return Channel(pixels, backgroundRed) | (Channel(pixels >>> 8, backgroundGreen) << 8) |
                (Channel(pixels >>> 16, backgroundBlue) << 16);

            Vector128<int> Channel(Vector128<int> values, int background)
            {
                Vector128<int> biased = (values & mask) * coverage + inverse * background + Vector128.Create(128);
                return (biased + (biased >>> 8)) >>> 8;
            }
        }

        private static void RejectTransparency() =>
            throw new NotSupportedException("RGB video conversion requires opaque pixels; composite transparency explicitly before conversion.");

        private int Sample(ReadOnlySpan<byte> row, int x)
        {
            int value = sourceBytes == 1 ? row[x] : MemoryMarshal.Cast<byte, ushort>(row)[x];
            if (value > sourceMaximum) { throw new InvalidDataException("A planar RGB sample exceeds its declared precision."); }
            return value;
        }

        private static int Coefficient(double value) => checked((int)Math.Round(value * Unit, MidpointRounding.AwayFromZero));
        private static byte Quantize(int value, int shift) => (byte)Math.Clamp((value + (1 << (shift - 1))) >> shift, 0, 255);
    }
}
