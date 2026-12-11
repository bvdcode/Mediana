// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal interface IJpegEntropySink
    {
        void Write(int slot, ReadOnlySpan<uint> codes, int symbol, int value, int length);
    }
}
