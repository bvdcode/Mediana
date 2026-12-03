// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Documents.Word
{
    /// <summary>Font selection and bounds for device-independent document pagination.</summary>
    public record WordLayoutOptions
    {
        /// <summary>Shared font, glyph and inline artwork resources for this layout.</summary>
        public TextOptions Text { get; init; } = new();
        public int MaximumPages { get; init; } = int.MaxValue;
        public int MaximumGlyphs { get; init; } = int.MaxValue;
        public int MaximumPathCommands { get; init; } = int.MaxValue;
    }
}
