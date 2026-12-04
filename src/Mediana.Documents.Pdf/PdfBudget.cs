// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal class PdfBudget(PdfReaderOptions options)
    {
        private int _values;
        private long _decoded;
        internal PdfReaderOptions Options { get; } = options;
        internal int ValueCheckpoint => _values;
        internal void RestoreValues(int checkpoint) => _values = checkpoint;
        internal int RemainingDecodedBytes => checked((int)(Options.MaximumDecodedBytes - _decoded));
        internal void Value(int depth, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (depth > Options.MaximumDepth || ++_values > Options.MaximumValues)
            { throw new InvalidDataException("PDF structural complexity exceeds its limit."); }
        }
        internal void Decoded(int count)
        {
            if (count > RemainingDecodedBytes) { throw new InvalidDataException("PDF decoded streams exceed their byte limit."); }
            _decoded += count;
        }
    }
}
