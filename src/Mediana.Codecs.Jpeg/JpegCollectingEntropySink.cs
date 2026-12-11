// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal readonly struct JpegCollectingEntropySink(JpegEntropyCache cache) : IJpegEntropySink
    {
        public void Write(int slot, ReadOnlySpan<uint> codes, int symbol, int value, int length)
            => cache.Record(slot, symbol, JpegOutput.EncodeAmplitude(value, length));
    }
}
