// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;
namespace Mediana.Documents.Presentation
{
    public record PresentationReaderOptions
    {
        public OpenXmlPackageOptions Package { get; init; } = new();
        public int MaximumSlides { get; init; } = int.MaxValue;
        public int MaximumShapes { get; init; } = int.MaxValue;
        public int MaximumGlyphs { get; init; } = int.MaxValue;
    }
}
