// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private (int Width, int Height) ReducedImageTarget(PdfObject obj, int depth)
        {
            if (samplesPerPoint is not double scale || depth != 0
                || Get(obj.Value, "ImageMask").Number != 0 || obj.Value.Get("SMask").Kind != PdfValueKind.Null
                || obj.Value.Get("Mask").Kind != PdfValueKind.Null)
            {
                return (int.MaxValue, int.MaxValue);
            }
            return ImageTarget(scale);
        }

        private static int JpegReduction(int width, int height, int targetWidth, int targetHeight)
        {
            int reduction = 1;
            while (reduction < 8 && (width - 1) / (reduction * 2) + 1 >= targetWidth
                && (height - 1) / (reduction * 2) + 1 >= targetHeight)
            {
                reduction *= 2;
            }
            return reduction;
        }

        private (int Width, int Height) ImageTarget(double scale) =>
            (Target(_state.Transform.M11, _state.Transform.M12, scale), Target(_state.Transform.M21, _state.Transform.M22, scale));

        private int Target(float x, float y, double scale) =>
            (int)Math.Clamp(Math.Ceiling(Math.Sqrt((double)x * x + (double)y * y) * scale), 1, int.MaxValue);
    }
}
