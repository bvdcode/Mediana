// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Drawing;
using Mediana.Core.Memory;

namespace Mediana.Documents.Pdf
{
    /// <summary>Separate limits for encoded data, decoded streams and structural complexity.</summary>
    public record PdfReaderOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        /// <summary>Shared external font resources. Embedded PDF fonts, encodings and declared advances remain authoritative.
        /// Inline artwork does not replace encoded PDF glyphs.</summary>
        public TextOptions Text { get; init; } = new() { SubstituteMissingFonts = true };

        /// <summary>Accepts bytes after EOI in a complete JPEG image carried by a PDF stream.</summary>
        public bool AllowTrailingJpegData { get => ValidationMode.AllowsRecovery() && field; init; } = true;

        public int MaximumInputBytes { get; init; } = int.MaxValue;
        public int MaximumDecodedBytes { get; init; } = int.MaxValue;
        public int MaximumObjects { get; init; } = int.MaxValue;
        public int MaximumValues { get; init; } = int.MaxValue;
        public int MaximumDepth { get; init; } = int.MaxValue;
        public int MaximumPages { get; init; } = int.MaxValue;
        public int MaximumOperations { get; init; } = int.MaxValue;
        /// <summary>Maximum encoded pixel count per source image. Rendering may reduce JPEG samples before allocation.</summary>
        public int MaximumImagePixels { get; init; } = int.MaxValue;
        public int MaximumImageBytes { get; init; } = int.MaxValue;
        /// <summary>Optional shared budget for retained image pixels and JPEG workspace.</summary>
        public MediaBufferAllocator? ImageAllocator { get; init; }
    }
}
