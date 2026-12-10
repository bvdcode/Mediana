// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    public static class SrgbPreview
    {
        /// <summary>Fits SDR planar integer YUV/GBR, monochrome luma, straight RGBA32 or ICC-tagged CMYK32 to a square-pixel sRGB preview in one pass.
        /// Uses the same nearest-neighbor grid as DisplayResize after SrgbConverter, including SAR and exact
        /// orthogonal rotation/reflection. Converts only selected pixels without a full-size RGB buffer.
        /// Requires a supported ICC profile or known color labels, and a known sample aspect ratio. Borrows input; returns an independent owned frame.</summary>
        public static VideoFrame Fit(VideoFrame input, VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitWithColorPolicy(input, null, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken);
        }

        /// <summary>Fits an sRGB preview with an explicit sample aspect ratio for frames that omit it.</summary>
        public static VideoFrame Fit(VideoFrame input, VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight,
            SampleAspectRatio unspecifiedSampleAspectRatio, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitWithColorPolicy(input, null, displayMatrix, maximumWidth, maximumHeight, unspecifiedSampleAspectRatio, allocator, cancellationToken);
        }

        /// <summary>Fits a preview using an embedded ICC transform, or the supplied policy for color labels.</summary>
        public static VideoFrame FitWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitCore(input, colorResolver, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, null, null);
        }

        /// <summary>Fits a color-managed preview using the supplied ratio when the frame has no sample aspect ratio.</summary>
        public static VideoFrame FitWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight, SampleAspectRatio unspecifiedSampleAspectRatio,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitCore(input, colorResolver, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, null, unspecifiedSampleAspectRatio);
        }

        /// <summary>Fits a preview with explicit PQ/HLG tone mapping, converting only the selected pixels.</summary>
        public static VideoFrame FitWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            HdrToneMappingOptions toneMapping, VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(toneMapping);
            return FitCore(input, colorResolver, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, toneMapping, null);
        }

        /// <summary>Fits a preview with explicit tone mapping and a sample aspect ratio for frames that omit it.</summary>
        public static VideoFrame FitWithColorPolicy(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            HdrToneMappingOptions toneMapping, VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight,
            SampleAspectRatio unspecifiedSampleAspectRatio, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(toneMapping);
            return FitCore(input, colorResolver, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, toneMapping, unspecifiedSampleAspectRatio);
        }

        private static VideoFrame FitCore(VideoFrame input, Func<VideoFormat, VideoColorInfo>? colorResolver,
            VideoDisplayMatrix displayMatrix, int maximumWidth, int maximumHeight, MediaBufferAllocator allocator,
            CancellationToken cancellationToken, HdrToneMappingOptions? toneMapping, SampleAspectRatio? unspecifiedSampleAspectRatio)
        {
            toneMapping?.Validate();
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            NearestNeighborMap map = CreateMap(input.Format, displayMatrix, maximumWidth, maximumHeight, unspecifiedSampleAspectRatio);
            return SrgbConverter.ApplyWithColorPolicy(input, colorResolver, map, SampleAspectRatio.Square, allocator, cancellationToken, toneMapping);
        }

        /// <summary>Fits a preview using an explicit source color interpretation without changing frame metadata.</summary>
        public static VideoFrame Fit(VideoFrame input, VideoColorInfo sourceColor, VideoDisplayMatrix displayMatrix,
            int maximumWidth, int maximumHeight, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitWithSourceColor(input, sourceColor, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, null);
        }

        /// <summary>Fits a preview using explicit source color and a sample aspect ratio for frames that omit it.</summary>
        public static VideoFrame Fit(VideoFrame input, VideoColorInfo sourceColor, VideoDisplayMatrix displayMatrix,
            int maximumWidth, int maximumHeight, SampleAspectRatio unspecifiedSampleAspectRatio,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            return FitWithSourceColor(input, sourceColor, displayMatrix, maximumWidth, maximumHeight, allocator, cancellationToken, unspecifiedSampleAspectRatio);
        }

        private static VideoFrame FitWithSourceColor(VideoFrame input, VideoColorInfo sourceColor, VideoDisplayMatrix displayMatrix,
            int maximumWidth, int maximumHeight, MediaBufferAllocator allocator, CancellationToken cancellationToken,
            SampleAspectRatio? unspecifiedSampleAspectRatio)
        {
            ArgumentNullException.ThrowIfNull(input);
            ArgumentNullException.ThrowIfNull(sourceColor);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            NearestNeighborMap map = CreateMap(input.Format, displayMatrix, maximumWidth, maximumHeight, unspecifiedSampleAspectRatio);
            return SrgbConverter.Apply(input, sourceColor, map, SampleAspectRatio.Square, allocator, cancellationToken);
        }

        private static NearestNeighborMap CreateMap(VideoFormat format, VideoDisplayMatrix displayMatrix, int maximumWidth,
            int maximumHeight, SampleAspectRatio? unspecifiedSampleAspectRatio)
        {
            unspecifiedSampleAspectRatio?.Validate();
            SampleAspectRatio aspectRatio = format.SampleAspectRatio ?? unspecifiedSampleAspectRatio
                ?? throw new NotSupportedException("A preview requires a known sample aspect ratio.");
            OrthogonalTransform orientation = OrthogonalTransform.FromMatrix(displayMatrix);
            return NearestNeighborMap.Fit(format, aspectRatio, orientation, maximumWidth, maximumHeight);
        }
    }
}
