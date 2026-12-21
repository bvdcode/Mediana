// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal class YuvAlphaComposite
    {
        private readonly int horizontal;
        private readonly int vertical;
        private readonly VideoAlpha alpha;
        private readonly int luma;
        private readonly int cb;
        private readonly int cr;

        internal YuvAlphaComposite(PlanarVideoPixelFormat pixels, VideoColorInfo color, VideoBackgroundColor background)
        {
            horizontal = pixels.HorizontalSubsampling;
            vertical = pixels.VerticalSubsampling;
            alpha = new(pixels.AlphaBitDepth);
            YuvSampleRange range = YuvSampleRange.Create(color.Range, pixels.BitDepth, pixels.ChromaBitDepth);
            double red = background.Red / 255d;
            double green = background.Green / 255d;
            double blue = background.Blue / 255d;
            if (red == green && green == blue)
            {
                luma = (int)Math.Round(range.LumaOffset + range.LumaScale * red);
                cb = cr = (int)range.ChromaOffset;
                return;
            }
            YuvRgbMatrix matrix = YuvRgbMatrix.Create(color.Matrix, color.Range);
            double y = green + matrix.RedWeight * (red - green) + matrix.BlueWeight * (blue - green);
            luma = (int)Math.Round(range.LumaOffset + range.LumaScale * y);
            cb = Chroma(blue - y, matrix.BlueWeight);
            cr = Chroma(red - y, matrix.RedWeight);

            int Chroma(double delta, double weight) => Math.Clamp(
                (int)Math.Round(range.ChromaOffset + range.ChromaScale * delta / (2 * (1 - weight))),
                0, (1 << pixels.ChromaBitDepth) - 1);
        }

        internal int Blend(VideoFrame input, int plane, int x, int y, int value)
        {
            if (plane == 0)
            {
                return VideoBackgroundColor.Blend(value, luma, alpha.Read(input.GetRow(3, y), x), alpha.Maximum);
            }

            // A subsampled chroma sample covers the visible part of its luma cell.
            int left = x * horizontal;
            int top = y * vertical;
            int width = Math.Min(horizontal, input.Format.Width - left);
            int height = Math.Min(vertical, input.Format.Height - top);
            int sum = 0;
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<byte> coverage = input.GetRow(3, top + row);
                for (int column = 0; column < width; column++)
                {
                    sum += alpha.Read(coverage, left + column);
                }
            }
            return VideoBackgroundColor.Blend(value, plane == 1 ? cb : cr, sum, width * height * alpha.Maximum);
        }
    }
}
