// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.OpenXml
{
    /// <summary>Bounds for read-only OPC packages. No package parts are extracted to disk.</summary>
    public record OpenXmlPackageOptions
    {
        public long MaximumInputBytes { get; init; } = long.MaxValue;
        public int MaximumParts { get; init; } = int.MaxValue;
        public int MaximumPartBytes { get; init; } = int.MaxValue;
        public long MaximumUncompressedBytes { get; init; } = long.MaxValue;
        public int MaximumXmlDepth { get; init; } = int.MaxValue;
        public int MaximumXmlElements { get; init; } = int.MaxValue;

        internal void Validate(string parameterName)
        {
            if (MaximumInputBytes <= 0 || MaximumParts <= 0 || MaximumPartBytes <= 0
                || MaximumUncompressedBytes <= 0 || MaximumXmlDepth <= 0 || MaximumXmlElements <= 0)
            { throw new ArgumentOutOfRangeException(parameterName); }
        }
    }
}
