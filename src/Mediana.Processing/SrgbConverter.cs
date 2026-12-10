// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    public static partial class SrgbConverter
    {
        private static readonly VideoColorInfo SrgbColor = new(ColorPrimaries.Bt709, TransferFunction.Srgb,
            MatrixCoefficients.Rgb, ColorRange.Full, ChromaLocation.Unspecified);

        /// <summary>Converts SDR planar integer YUV/GBR, monochrome luma, straight RGBA32, black and white, ICC-tagged CMYK32 or premultiplied float32 RGBA to full-range straight sRGB RGBA32.
        /// Uses supported ICC v2/v4 matrix/TRC or CMYK LUT profiles, or known source color parameters.
        /// Borrows input; returns an independently disposable frame.
        /// Tightly packed RGBA can share pixel storage when its resolved sRGB interpretation agrees with all declared color labels.
        /// Clips nominal source RGB before display transfer and target RGB to the sRGB gamut.
        /// Explicitly extended transfer curves preserve their encoded range through the source conversion.
        /// BT.709 and SMPTE 240M use an ideal BT.1886 reference display. Does not perform HDR tone mapping.</summary>
        public static VideoFrame Apply(VideoFrame input, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            return ApplyWithColorPolicy(input, null, allocator, cancellationToken);
        }

        /// <summary>Uses the explicitly supplied source color interpretation in place of the frame metadata.</summary>
        public static VideoFrame Apply(VideoFrame input, VideoColorInfo sourceColor, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            NearestNeighborMap map = new(input.Format.Width, input.Format.Height, input.Format.Width, input.Format.Height,
                OrthogonalTransform.Identity);
            return Apply(input, sourceColor, map, input.Format.SampleAspectRatio, allocator, cancellationToken);
        }

        internal static VideoFrame Apply(VideoFrame input, VideoColorInfo sourceColor, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sourceColor);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            return Apply(input, sourceColor, map, aspectRatio, allocator, new SdrRgbTransform(sourceColor.Primaries, sourceColor.Transfer), cancellationToken);
        }

        private static VideoFrame Apply<TTransform>(VideoFrame input, VideoColorInfo sourceColor, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, TTransform transform, CancellationToken cancellationToken)
            where TTransform : struct, IRgbPixelTransform
        {
            VideoPixelFormat pixels = input.Format.PixelFormat;
            if (pixels == VideoPixelFormat.Gray8)
            {
                return ApplyGray<byte, TTransform>(input, sourceColor.Range, 8, map, aspectRatio, allocator, transform, cancellationToken);
            }
            if (pixels == VideoPixelFormat.Gray10)
            {
                return ApplyGray<ushort, TTransform>(input, sourceColor.Range, 10, map, aspectRatio, allocator, transform, cancellationToken);
            }
            if (pixels == VideoPixelFormat.Gray12)
            {
                return ApplyGray<ushort, TTransform>(input, sourceColor.Range, 12, map, aspectRatio, allocator, transform, cancellationToken);
            }
            if (pixels == VideoPixelFormat.Gray14)
            {
                return ApplyGray<ushort, TTransform>(input, sourceColor.Range, 14, map, aspectRatio, allocator, transform, cancellationToken);
            }
            if (pixels == VideoPixelFormat.Gray16)
            {
                return ApplyGray<ushort, TTransform>(input, sourceColor.Range, 16, map, aspectRatio, allocator, transform, cancellationToken);
            }
            PlanarVideoPixelFormat? planar = pixels as PlanarVideoPixelFormat;
            bool gbr = planar?.ColorModel == PlanarColorModel.Gbr;
            bool floating = input.Format.PixelFormat == VideoPixelFormat.RgbaFloat32Premultiplied;
            if (planar?.ColorModel == PlanarColorModel.Yuv)
            {
                return ApplyYuv(input, sourceColor, map, aspectRatio, allocator, planar, transform, cancellationToken);
            }
            if ((!gbr && !floating && input.Format.PixelFormat != VideoPixelFormat.Rgba32 && input.Format.PixelFormat != VideoPixelFormat.Bilevel1) ||
                sourceColor.Matrix != MatrixCoefficients.Rgb ||
                sourceColor.Range != ColorRange.Full || sourceColor.ChromaLocation != ChromaLocation.Unspecified)
            {
                throw new NotSupportedException("RGB conversion requires a supported full-range pixel format with an RGB matrix and no chroma subsampling.");
            }
            if (floating) { return ApplyFloatingRgba(input, map, aspectRatio, allocator, transform, cancellationToken); }
            if (input.Format.PixelFormat == VideoPixelFormat.Rgba32 && CanRetain(input, sourceColor, map, aspectRatio))
            {
                VideoFormat original = input.Format;
                if (original.Color == SrgbColor) { return input.Retain(); }
                VideoFormat resolved = new(original.Width, original.Height, original.PixelFormat, SrgbColor, aspectRatio,
                    null, original.ScanMode, original.FullFrameHeight);
                return input.WithFormat(resolved);
            }
            if (!gbr)
            {
                return ApplyPacked(input, map, aspectRatio, allocator, transform, cancellationToken);
            }
            return ApplyPlanar(input, sourceColor, map, aspectRatio, allocator, planar!, default(YuvRgbMatrix), transform, cancellationToken);
        }

        private static VideoFrame ApplyYuv<TTransform>(VideoFrame input, VideoColorInfo color, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, PlanarVideoPixelFormat planar,
            TTransform transform, CancellationToken cancellationToken) where TTransform : struct, IRgbPixelTransform
        {
            return color.Matrix switch
            {
                MatrixCoefficients.Bt2020Constant or MatrixCoefficients.ChromaticityConstant => ApplyPlanar(input, color, map, aspectRatio,
                    allocator, planar, new ConstantLuminanceYuvMatrix(color, planar.BitDepth, planar.ChromaBitDepth), transform, cancellationToken),
                MatrixCoefficients.ICtCp or MatrixCoefficients.IptC2 => ApplyPlanar(input, color, map, aspectRatio,
                    allocator, planar, new PerceptualYuvMatrix(color, planar.BitDepth, planar.ChromaBitDepth), transform, cancellationToken),
                _ => ApplyPlanar(input, color, map, aspectRatio, allocator, planar,
                    YuvRgbMatrix.CreateForDecoding(color, planar.BitDepth, planar.ChromaBitDepth), transform, cancellationToken)
            };
        }

        private static VideoFrame ApplyPlanar<TMatrix, TTransform>(VideoFrame input, VideoColorInfo color, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, PlanarVideoPixelFormat planar, TMatrix matrix,
            TTransform transform, CancellationToken cancellationToken)
            where TMatrix : struct, IYuvDecodeMatrix where TTransform : struct, IRgbPixelTransform
        {
            VideoFormat format = new(map.OutputWidth, map.OutputHeight, VideoPixelFormat.Rgba32, SrgbColor, aspectRatio, null,
                VideoScanGeometry.Map(input.Format.ScanMode, map), VideoScanGeometry.FullFrameHeight(input.Format, map.OutputHeight));
            PlaneLayout[] planes = format.CreateTightLayout();
            using WritableMediaBuffer writable = allocator.Allocate(checked((int)planes[0].EndOffset));
            if (planar.ColorModel == PlanarColorModel.Gbr)
            {
                if (planar.BitDepth > 8) { RenderGbr<ushort, TTransform>(input, writable.Span, map, planar.BitDepth, transform, cancellationToken); }
                else { RenderGbr<byte, TTransform>(input, writable.Span, map, planar.BitDepth, transform, cancellationToken); }
            }
            else
            {
                switch (planar.BitDepth > 8, planar.ChromaBitDepth > 8)
                {
                    case (false, false):
                        RenderYuv<byte, byte, TMatrix, TTransform>(input, writable.Span, map, matrix, color, transform, cancellationToken);
                        break;
                    case (false, true):
                        RenderYuv<byte, ushort, TMatrix, TTransform>(input, writable.Span, map, matrix, color, transform, cancellationToken);
                        break;
                    case (true, false):
                        RenderYuv<ushort, byte, TMatrix, TTransform>(input, writable.Span, map, matrix, color, transform, cancellationToken);
                        break;
                    case (true, true):
                        RenderYuv<ushort, ushort, TMatrix, TTransform>(input, writable.Span, map, matrix, color, transform, cancellationToken);
                        break;
                }
            }
            if (planar.AlphaBitDepth != 0)
            {
                ApplyPlanarAlpha(input, writable.Memory.Span, map, planar.AlphaBitDepth, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer buffer = writable.Publish();
            return new VideoFrame(format, buffer, planes, input.Timestamp, input.Duration, input.Presentation);
        }

        private static bool CanRetain(VideoFrame input, VideoColorInfo sourceColor, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio)
        {
            PlaneLayout plane = input.Planes[0];
            int rowBytes = checked(input.Format.Width * 4);
            return sourceColor == SrgbColor && input.Format.ColorDescription is null && input.Format.Color is
            {
                Primaries: ColorPrimaries.Unspecified or ColorPrimaries.Bt709,
                Transfer: TransferFunction.Unspecified or TransferFunction.Srgb,
                Matrix: MatrixCoefficients.Unspecified or MatrixCoefficients.Rgb,
                Range: ColorRange.Unspecified or ColorRange.Full,
                ChromaLocation: ChromaLocation.Unspecified,
                FieldChromaLocations: null
            }
                && map.IsIdentity && input.Format.SampleAspectRatio == aspectRatio
                && plane.Offset == 0 && plane.Stride == rowBytes && input.Data.Length == (long)rowBytes * input.Format.Height;
        }

        private static void RenderYuv<TLuma, TChroma, TMatrix, TTransform>(VideoFrame input, Span<byte> output, NearestNeighborMap map, TMatrix matrix,
            VideoColorInfo color, TTransform transform, CancellationToken cancellationToken)
            where TLuma : unmanaged, IBinaryInteger<TLuma> where TChroma : unmanaged, IBinaryInteger<TChroma>
            where TMatrix : struct, IYuvDecodeMatrix
            where TTransform : struct, IRgbPixelTransform
        {
            int cachedRow = -1;
            ReadOnlySpan<TLuma> luma = default;
            BilinearChromaRow<TChroma> cb = default;
            BilinearChromaRow<TChroma> cr = default;
            for (int y = 0; y < map.OutputHeight; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<byte> row = output.Slice(y * map.OutputWidth * 4, map.OutputWidth * 4);
                for (int x = 0; x < map.OutputWidth; x++)
                {
                    if ((x & 255) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    int sourceX = map.SourceX(x, y);
                    int sourceY = map.SourceY(x, y);
                    if (sourceY != cachedRow)
                    {
                        luma = MemoryMarshal.Cast<byte, TLuma>(input.GetRow(0, sourceY));
                        cb = new(input, 1, sourceY, color.ChromaLocation, color.FieldChromaLocations);
                        cr = new(input, 2, sourceY, color.ChromaLocation, color.FieldChromaLocations);
                        cachedRow = sourceY;
                    }
                    (double red, double green, double blue) = matrix.Convert(double.CreateChecked(luma[sourceX]), cb.Sample(sourceX), cr.Sample(sourceX));
                    Span<byte> pixel = row.Slice(x * 4, 4);
                    if (TMatrix.ProducesLinearRgb)
                    {
                        transform.WriteLinear(pixel, red, green, blue, 255);
                    }
                    else
                    {
                        transform.Write(pixel, red, green, blue, 255);
                    }
                }
            }
        }

        private static void RenderPacked<TTransform>(VideoFrame input, Span<byte> output, NearestNeighborMap map, TTransform transform,
            CancellationToken cancellationToken) where TTransform : IPackedPixelTransform
        {
            int cachedRow = -1;
            ReadOnlySpan<byte> source = default;
            for (int y = 0; y < map.OutputHeight; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<byte> row = output.Slice(y * map.OutputWidth * 4, map.OutputWidth * 4);
                for (int x = 0; x < map.OutputWidth; x++)
                {
                    if ((x & 255) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    int sourceY = map.SourceY(x, y);
                    if (sourceY != cachedRow)
                    {
                        source = input.GetRow(0, sourceY);
                        cachedRow = sourceY;
                    }
                    ReadOnlySpan<byte> pixel = source.Slice(map.SourceX(x, y) * 4, 4);
                    transform.WritePixel(row.Slice(x * 4, 4), pixel);
                }
            }
        }

        private static void RenderBilevel<TTransform>(VideoFrame input, Span<byte> output, NearestNeighborMap map, TTransform transform,
            CancellationToken cancellationToken) where TTransform : IPackedPixelTransform
        {
            Span<byte> colors = stackalloc byte[8];
            transform.WritePixel(colors[..4], [255, 255, 255, 255]);
            transform.WritePixel(colors[4..], [0, 0, 0, 255]);
            ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(colors);
            Span<uint> destination = MemoryMarshal.Cast<byte, uint>(output);
            int cachedRow = -1;
            ReadOnlySpan<byte> source = default;
            for (int y = 0; y < map.OutputHeight; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<uint> row = destination.Slice(y * map.OutputWidth, map.OutputWidth);
                for (int x = 0; x < row.Length; x++)
                {
                    if ((x & 255) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    int sourceY = map.SourceY(x, y);
                    if (sourceY != cachedRow)
                    {
                        source = input.GetRow(0, sourceY);
                        cachedRow = sourceY;
                    }
                    int sourceX = map.SourceX(x, y);
                    row[x] = pixels[(source[sourceX >> 3] >> (7 - (sourceX & 7))) & 1];
                }
            }
        }
    }
}
