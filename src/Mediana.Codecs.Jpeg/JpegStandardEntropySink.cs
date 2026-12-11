// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal readonly struct JpegStandardEntropySink(JpegOutput output) : IJpegEntropySink
    {
        public void Write(int slot, ReadOnlySpan<uint> codes, int symbol, int value, int length)
            => output.WriteSymbol(codes[symbol], JpegOutput.EncodeAmplitude(value, length), length);
    }
}
