// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal static class PdfImageSamples
    {
        internal static void ValidateDimensions(int width, int height, int maximumPixels)
        {
            if (width <= 0 || height <= 0 || (long)width * height > maximumPixels)
            { throw new InvalidDataException("PDF image exceeds its pixel limit."); }
        }
        internal static int DeviceComponents(string space) => space switch
        {
            "DeviceGray" or "G" => 1,
            "DeviceRGB" or "RGB" => 3,
            "DeviceCMYK" or "CMYK" => 4,
            _ => throw new NotSupportedException("Unsupported PDF color space: " + space)
        };

        internal static int RowBytes(int width, int channels, int bits)
        {
            long bytes = ((long)width * channels * bits + 7) / 8;
            return bytes <= int.MaxValue ? (int)bytes : throw new InvalidDataException("PDF image row exceeds its byte limit.");
        }
    }
}
