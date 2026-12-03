// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.OpenXml;

namespace Mediana.Documents.Word
{
    internal record BinaryWordPictureData(string Format, ReadOnlyMemory<byte> Bytes, double Width, double Height, OpenXmlRelativeRectangle Crop, string? Unsupported = null);
}
