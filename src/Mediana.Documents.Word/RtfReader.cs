// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    /// <summary>Reads Rich Text Format into the shared Word layout model.</summary>
    public static class RtfReader
    {
        public static bool HasSignature(ReadOnlySpan<byte> prefix) => prefix.StartsWith("{\\rtf1"u8);

        public static WordDocument Read(ReadOnlyMemory<byte> input, WordReaderOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new();
            if (options.MaximumCharacters <= 0 || options.MaximumBlocks <= 0 || options.Package.MaximumXmlDepth <= 0
                || options.Package.MaximumUncompressedBytes <= 0 || options.Package.MaximumPartBytes <= 0
                || options.Package.MaximumInputBytes <= 0 || options.Package.MaximumParts <= 0)
            { throw new ArgumentOutOfRangeException(nameof(options)); }
            if (input.Length > options.Package.MaximumInputBytes) { throw new InvalidDataException("RTF exceeds MaximumInputBytes."); }
            if (!HasSignature(input.Span)) { throw new InvalidDataException("Missing RTF signature."); }
            return new RtfDocumentParser(options, cancellationToken).Parse(input.Span);
        }
    }
}
