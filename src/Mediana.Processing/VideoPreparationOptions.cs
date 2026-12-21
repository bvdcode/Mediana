// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    public record VideoPreparationOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public int? MaximumWidth { get; init; }
        public int? MaximumHeight { get; init; }
        /// <summary>Also apply the bounds to the square-pixel display image. By default the limits constrain oriented sample counts.</summary>
        public bool LimitDisplayDimensions { get; init; }

        /// <summary>Checks whether the source fits the output bounds without resizing or changing its display matrix.</summary>
        public bool FitsDimensions(VideoFormat format, VideoDisplayMatrix displayMatrix)
        {
            ArgumentNullException.ThrowIfNull(format);
            if (MaximumWidth is null && MaximumHeight is null)
            {
                return true;
            }
            bool swap = OrthogonalTransform.FromMatrix(displayMatrix).SwapsAxes;
            int? width = swap ? MaximumHeight : MaximumWidth;
            int? height = swap ? MaximumWidth : MaximumHeight;
            return format.Width <= (width ?? int.MaxValue) && format.Height <= HeightLimit(format, width, height);
        }

        internal (int Width, int Height) FitEven(VideoFormat oriented)
        {
            int height = HeightLimit(oriented, MaximumWidth, MaximumHeight);
            if (height < 2)
            {
                throw new NotSupportedException("The display bounds cannot accommodate an even picture with the source aspect ratio.");
            }
            return ResizeGeometry.FitEven(oriented, MaximumWidth ?? oriented.Width, height);
        }

        private int HeightLimit(VideoFormat format, int? width, int? height)
        {
            int limit = height ?? format.Height;
            if (!LimitDisplayDimensions || width is not int maximum || format.SampleAspectRatio is not SampleAspectRatio aspect ||
                aspect.Numerator <= aspect.Denominator)
            {
                return limit;
            }

            // SAR preserves display aspect. The rounded display width must stay strictly below maximum + 0.5.
            Int128 displayWidth = (Int128)format.Width * aspect.Numerator;
            Int128 threshold = (2 * (Int128)maximum + 1) * aspect.Denominator * format.Height;
            Int128 scaledHeight = (threshold - 1) / (2 * displayWidth);
            return (int)Int128.Min(limit, scaledHeight);
        }

        /// <summary>Fits an odd-sized picture to even YUV420P8 dimensions for encoders requiring aligned geometry.</summary>
        public bool FitEvenDimensions { get; init; }
        /// <summary>Explicit single-field spatial interpolation before resizing or encoding. Null preserves strict scan handling.
        /// Produces one progressive frame per input at unchanged timing; it does not double the output frame rate.</summary>
        public VideoFieldSelection? InterlacedField { get => ValidationMode.AllowsRecovery() ? field : null; init; } = VideoFieldSelection.Leading;
        /// <summary>Explicitly replaces source color labels and their source-description interpretation without
        /// converting samples. Null uses the configured policy or preserves the decoded interpretation. Callers must establish the replacement
        /// from knowledge of the source; this option does not infer missing characteristics.</summary>
        public VideoColorInfo? SourceColorInterpretation { get; init; }
        /// <summary>Explicit color policy applied when no source interpretation is supplied. Null preserves strict decoded labels.</summary>
        public Func<VideoFormat, VideoColorInfo>? ColorResolver { get => ValidationMode.AllowsRecovery() ? field : null; init; } = VideoColorPolicy.ResolveForEncoding;
        /// <summary>Receives field-interpolation, color-interpretation and sample-precision warnings when a source format is configured.</summary>
        public Action<string>? WarningHandler { get; init; }
        /// <summary>Null preserves decoded precision. Selecting a lower sample precision explicitly permits rounded
        /// sample conversion; it does not permit changing colorimetry or tone mapping.</summary>
        public VideoPixelFormat? OutputPixelFormat { get; init; }
        /// <summary>Composite straight alpha over this background for opaque output. Null requires opaque input.</summary>
        public VideoBackgroundColor? BackgroundColor { get; init; }
        /// <summary>Explicitly permits packed RGB or planar GBR conversion to YUV420P8 before orientation and scaling.</summary>
        public RgbVideoConversionOptions? RgbConversion { get; init; }
    }
}
