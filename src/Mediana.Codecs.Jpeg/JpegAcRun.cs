// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    /// <summary>One or two complete AC codes, including amplitudes. A single code uses the same slot twice.</summary>
    internal readonly record struct JpegAcRun(byte BitCount, byte First, byte Last, short FirstValue, short LastValue);
}
