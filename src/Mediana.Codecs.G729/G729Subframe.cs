// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G729
{
    internal readonly record struct G729Subframe(int Pitch, int FixedIndex, int PulseSigns, int GainIndex);
}
