// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Compound;

namespace Mediana.Documents.Word
{
    internal static class WordCompoundInput
    {
        internal static CompoundFile Open(ReadOnlyMemory<byte> input, WordReaderOptions options, CancellationToken cancellationToken)
        {
            if (options.MaximumCharacters <= 0 || options.MaximumBlocks <= 0
                || options.Package.MaximumParts <= 0 || options.Package.MaximumPartBytes <= 0
                || options.Package.MaximumInputBytes <= 0 || options.Package.MaximumUncompressedBytes <= 0)
            { throw new ArgumentOutOfRangeException(nameof(options)); }
            if (input.Length > options.Package.MaximumInputBytes) { throw new InvalidDataException("Office document exceeds MaximumInputBytes."); }
            int limit = Math.Min(options.Package.MaximumParts, int.MaxValue / 4) * 4;
            return new(input, limit, cancellationToken);
        }
    }
}
