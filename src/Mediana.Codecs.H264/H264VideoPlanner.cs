// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    public static class H264VideoPlanner
    {
        /// <summary>Plans even 4:2:0 storage without enlargement, preserving the declared display aspect.
        /// Use the geometry after orientation and field preparation, and the fastest output cadence
        /// when presentation intervals vary. This method does not consume input frames.</summary>
        public static H264VideoPlan Plan(VideoFormat geometry, FrameRate frameRate,
            int? maximumWidth = null, int? maximumHeight = null)
        {
            ArgumentNullException.ThrowIfNull(geometry);
            frameRate.Validate();
            int widthLimit = Math.Min(maximumWidth ?? geometry.Width, H264EncodingLevel.MaximumDimension);
            int heightLimit = Math.Min(maximumHeight ?? geometry.Height, H264EncodingLevel.MaximumDimension);
            if (Math.Min(widthLimit, geometry.Width) < 2 || Math.Min(heightLimit, geometry.Height) < 2)
            {
                return new("The source dimensions and requested bounds must allow an even H.264 picture.");
            }
            if (!H264EncodingLevel.SupportsRate(1, frameRate.Numerator, frameRate.Denominator))
            {
                return new("The requested frame rate exceeds H.264 level 4.1.");
            }

            int low = 1;
            int high = Math.Min(widthLimit, geometry.Width) / 2;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                (int width, int height) = ResizeGeometry.FitEven(geometry, middle * 2, heightLimit);
                int columns = H264EncodingLevel.InMacroblocks(width);
                int rows = H264EncodingLevel.InMacroblocks(height);
                if (H264EncodingLevel.SupportsPicture(columns, rows) &&
                    H264EncodingLevel.SupportsRate(columns * rows, frameRate.Numerator, frameRate.Denominator))
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }
            for (int bound = low * 2; bound >= 2; bound -= 2)
            {
                (int width, int height) = ResizeGeometry.FitEven(geometry, bound, heightLimit);
                if (ResizeGeometry.TryPreserveDisplayAspect(geometry, width, height, out SampleAspectRatio? aspect) &&
                    (aspect is null || H264EncodingLevel.SupportsAspectRatio(aspect.Value)))
                {
                    return new(width, height, bound, heightLimit, aspect);
                }
            }
            return new("The source display aspect ratio cannot be represented in the requested H.264 profile.");
        }
    }
}
