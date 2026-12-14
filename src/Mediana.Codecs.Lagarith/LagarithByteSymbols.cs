// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Lagarith
{
    internal ref struct LagarithByteSymbols(ReadOnlySpan<byte> data) : ILagarithSymbolReader
    {
        private ReadOnlySpan<byte> remaining = data;

        public byte ReadSymbol()
        {
            if (remaining.IsEmpty)
            {
                throw new InvalidDataException("The Lagarith zero-run data is truncated.");
            }
            byte value = remaining[0];
            remaining = remaining[1..];
            return value;
        }
    }
}
