// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs
{
    [Flags]
    public enum ImageEncoderFeatures
    {
        None = 0,
        SampleAspectRatio = 1,
        /// <summary>Accepts opaque, one-bit sRGB input in addition to RGBA32.</summary>
        Bilevel1 = 2
    }
}
