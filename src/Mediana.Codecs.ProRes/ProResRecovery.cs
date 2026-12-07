// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.ProRes
{
    [Flags]
    internal enum ProResRecovery
    {
        None = 0,
        LegacyAlpha = 1,
        MissingChroma = 2
    }
}
