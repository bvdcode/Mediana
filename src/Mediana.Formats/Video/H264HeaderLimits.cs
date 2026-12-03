// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal readonly record struct H264HeaderLimits(int? MaxPicturePixels, int MaxConfigurationBytes, int MaxParameterSetBytes)
    {
        public static H264HeaderLimits Default => new(null, int.MaxValue, int.MaxValue);
    }
}
