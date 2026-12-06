// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Documents.OpenXml;

namespace Mediana.Documents.Word
{
    /// <summary>Package limits and explicit policies for incomplete document measurements.</summary>
    public record WordReaderOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public OpenXmlPackageOptions Package { get; init; } = new();
        public bool AllowFractionalMeasurements { get => ValidationMode.AllowsRecovery() && field; init; } = true;
        public WordPageSize? DefaultPageSize { get; init; }
        public int MaximumCharacters { get; init; } = int.MaxValue;
        public int MaximumBlocks { get; init; } = int.MaxValue;
    }
}
