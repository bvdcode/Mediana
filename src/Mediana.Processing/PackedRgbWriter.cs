// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    /// <summary>Writes packed RGB rows in the source primaries and transfer function, without an intermediate frame.</summary>
    public static class PackedRgbWriter
    {
        /// <summary>Writes straight RGBA32 or eight-bit planar or two-plane YCbCr to a caller-owned buffer with a positive byte stride.
        /// Each chroma sample is replicated across its sampling block within the same field.
        /// Supply sourceColor to override the YCbCr matrix and range, for example when a stream omits the matrix.
        /// Row padding and X bytes are preserved. RGB layouts without alpha discard it without blending.</summary>
        public static void Write(VideoFrame input, Span<byte> destination, int stride, PackedRgbLayout layout,
            VideoColorInfo? sourceColor = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            RgbBytePacking packing = RgbBytePacking.Create(layout);
            VideoFormat format = input.Format;
            int rowBytes = checked(format.Width * packing.Bytes);
            ArgumentOutOfRangeException.ThrowIfLessThan(stride, rowBytes);
            if ((long)(format.Height - 1) * stride + rowBytes > destination.Length)
            {
                throw new ArgumentException("The packed image does not fit the destination.", nameof(destination));
            }
            if (input.Data.Span.Overlaps(destination))
            {
                throw new ArgumentException("The destination must not overlap the source frame.", nameof(destination));
            }

            if (format.PixelFormat == VideoPixelFormat.Rgba32)
            {
                for (int y = 0; y < format.Height; y++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReadOnlySpan<byte> row = input.GetRow(0, y);
                    Span<byte> output = destination.Slice(y * stride, rowBytes);
                    if (layout == PackedRgbLayout.Rgba32)
                    {
                        row.CopyTo(output);
                    }
                    else
                    {
                        Repack(row, output, packing);
                    }
                }
                return;
            }

            int horizontal = 2;
            int vertical = 2;
            int pairedCb = -1;
            if (format.PixelFormat is PlanarVideoPixelFormat
                { ColorModel: PlanarColorModel.Yuv, BitDepth: 8, ChromaBitDepth: 8, AlphaBitDepth: 0 } planar)
            {
                horizontal = planar.HorizontalSubsampling;
                vertical = planar.VerticalSubsampling;
            }
            else if (format.PixelFormat == VideoPixelFormat.Nv12) { pairedCb = 0; }
            else if (format.PixelFormat == VideoPixelFormat.Nv21) { pairedCb = 1; }
            else
            {
                throw new NotSupportedException("Packed RGB output requires straight RGBA32 or eight-bit YCbCr without alpha.");
            }
            VideoColorInfo color = sourceColor ?? format.GetColorInterpretation();
            PackedYuvMatrix matrix = new(YuvRgbMatrix.Create(color.Matrix, color.Range));
            int step = format.ScanMode is VideoScanMode.TopFieldFirst or VideoScanMode.BottomFieldFirst ? 2 : 1;
            for (int y = 0; y < format.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int chromaRow = y / step / vertical * step + y % step;
                matrix.WriteRow(input.GetRow(0, y), input.GetRow(1, chromaRow), pairedCb < 0 ? input.GetRow(2, chromaRow) : default,
                    horizontal, destination.Slice(y * stride, rowBytes), packing, pairedCb);
            }
        }

        private static void Repack(ReadOnlySpan<byte> row, Span<byte> output, in RgbBytePacking packing)
        {
            int source = 0;
            int target = 0;
            if (Vector128.IsHardwareAccelerated)
            {
                for (; source <= row.Length - 16; source += 16)
                {
                    packing.WriteFour(output[target..], Vector128.Create(row[source..]));
                    target += 4 * packing.Bytes;
                }
            }
            for (; source < row.Length; source += 4)
            {
                packing.Write(output[target..], row[source], row[source + 1], row[source + 2], row[source + 3]);
                target += packing.Bytes;
            }
        }
    }
}
