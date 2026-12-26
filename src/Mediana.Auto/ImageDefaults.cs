// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
using Mediana.Documents.Pdf;
using Mediana.Drawing;

namespace Mediana
{
    internal static class ImageDefaults
    {
        internal static int MaximumBufferLength => Array.MaxLength;
        internal static int MaximumRgbaPixels => Array.MaxLength / 4;
        internal static OpenXmlPackageOptions PackageOptions { get; } = new();
        internal static PdfReaderOptions PdfReaderOptions { get; } = new()
        {
            MaximumInputBytes = Array.MaxLength,
            MaximumDecodedBytes = Array.MaxLength,
            MaximumImageBytes = Array.MaxLength,
            MaximumImagePixels = Array.MaxLength / 4
        };

        internal static DrawingRenderOptions DrawingOptions(int? width = null) => new()
        {
            Width = width,
            MaximumSamples = Array.MaxLength / 4,
            MaximumEffectBytes = long.MaxValue
        };

        internal static PdfRenderOptions PdfRenderOptions { get; } = new()
        {
            AllowPartialRendering = true,
            MaximumSamples = Array.MaxLength / 4,
            MaximumWorkingBytes = long.MaxValue
        };
    }
}
