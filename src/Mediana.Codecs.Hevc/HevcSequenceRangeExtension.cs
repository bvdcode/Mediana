// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    internal readonly record struct HevcSequenceRangeExtension(bool TransformSkipRotation, bool TransformSkipContexts,
        bool ImplicitRdpcm, bool ExplicitRdpcm, bool ExtendedPrecision, bool IntraSmoothingDisabled,
        bool HighPrecisionOffsets, bool PersistentRice, bool BypassAlignment);
}
