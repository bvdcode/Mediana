// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    [Flags]
    internal enum HevcCompatibilityNotice
    {
        None = 0,
        UnspecifiedProfile = 1,
        PcmMinimum = 2,
        TransformSkipMaximum = 4,
        VersionOneParameterExtensions = 8,
        AdditionalCodedLayers = 16
    }
}
