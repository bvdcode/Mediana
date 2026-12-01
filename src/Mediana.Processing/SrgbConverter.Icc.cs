// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    public static partial class SrgbConverter
    {
        /// <summary>Applies an embedded ICC transform when present; otherwise resolves the source color labels
        /// with the supplied policy. The policy is never used to replace an embedded ICC profile.</summary>
        public static VideoFrame ApplyWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            NearestNeighborMap map = new(input.Format.Width, input.Format.Height, input.Format.Width, input.Format.Height,
                OrthogonalTransform.Identity);
            return ApplyWithColorPolicy(input, colorResolver, map, input.Format.SampleAspectRatio, allocator, cancellationToken);
        }

        internal static VideoFrame ApplyWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            NearestNeighborMap map, SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, CancellationToken token,
            HdrToneMappingOptions? toneMapping = null)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            token.ThrowIfCancellationRequested();
            if (input.Format.ColorDescription is IccColorDescription profile)
            {
                if (input.Format.PixelFormat == VideoPixelFormat.Cmyk32)
                {
                    if (input.Format.Color.Range != ColorRange.Full || input.Format.Color.Matrix != MatrixCoefficients.Unspecified)
                    { throw new NotSupportedException("ICC CMYK conversion requires full-range ink coverage without an RGB or YUV matrix."); }
                    return ApplyPacked(input, map, aspectRatio, allocator, IccCmykTransform.Get(profile, token), token);
                }
                if ((input.Format.PixelFormat != VideoPixelFormat.Rgba32) ||
                    input.Format.Color.Matrix != MatrixCoefficients.Rgb || input.Format.Color.Range != ColorRange.Full)
                {
                    throw new NotSupportedException("ICC conversion requires full-range straight RGBA32 samples.");
                }
                return ApplyPacked(input, map, aspectRatio, allocator, IccRgbTransform.Get(profile, token), token);
            }
            if (input.Format.ColorDescription is RgbChromaticitiesColorDescription chromaticities)
            {
                SdrRgbTransform transform = new(RgbPrimariesTransform.ToSrgb(chromaticities.Chromaticities), input.Format.Color.Transfer);
                return Apply(input, input.Format.Color, map, aspectRatio, allocator, transform, token);
            }
            VideoColorInfo source = colorResolver?.Invoke(input.Format) ?? input.Format.GetColorInterpretation();
            if (toneMapping is not null && source.Transfer is TransferFunction.Pq or TransferFunction.Hlg)
            {
                return Apply(input, source, map, aspectRatio, allocator, new HdrRgbTransform(source.Primaries, source.Transfer, toneMapping), token);
            }
            return Apply(input, source, map, aspectRatio, allocator, token);
        }

        private static VideoFrame ApplyPacked<TTransform>(VideoFrame input, NearestNeighborMap map, SampleAspectRatio? aspectRatio,
            MediaBufferAllocator allocator, TTransform transform, CancellationToken token) where TTransform : IPackedPixelTransform
        {
            VideoFormat format = new(map.OutputWidth, map.OutputHeight, VideoPixelFormat.Rgba32, SrgbColor, aspectRatio, null,
                VideoScanGeometry.Map(input.Format.ScanMode, map), VideoScanGeometry.FullFrameHeight(input.Format, map.OutputHeight));
            PlaneLayout[] planes = format.CreateTightLayout();
            using WritableMediaBuffer writable = allocator.Allocate(checked((int)planes[0].EndOffset));
            if (input.Format.PixelFormat == VideoPixelFormat.Bilevel1)
            {
                RenderBilevel(input, writable.Span, map, transform, token);
            }
            else
            {
                RenderPacked(input, writable.Span, map, transform, token);
            }
            token.ThrowIfCancellationRequested();
            using MediaBuffer buffer = writable.Publish();
            return new(format, buffer, planes, input.Timestamp, input.Duration, input.Presentation);
        }
    }
}
