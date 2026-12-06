// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly record struct YuvSampleRange(double LumaOffset, double LumaScale, double ChromaOffset, double ChromaScale)
    {
        public static YuvSampleRange Create(ColorRange range, int bitDepth)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(bitDepth, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitDepth, 16);
            int scale = 1 << (bitDepth - 8);
            int maximum = (1 << bitDepth) - 1;
            return range switch
            {
                ColorRange.Limited => new(16 * scale, 219 * scale, 128 * scale, 224 * scale),
                ColorRange.Full => new(0, maximum, 128 * scale, maximum),
                ColorRange.Unspecified => throw new NotSupportedException("YCbCr conversion requires an explicit color range."),
                _ => throw new ArgumentOutOfRangeException(nameof(range))
            };
        }

        public (double Y, double Cb, double Cr) Normalize(double luma, double cb, double cr) =>
            ((luma - LumaOffset) / LumaScale, (cb - ChromaOffset) / ChromaScale, (cr - ChromaOffset) / ChromaScale);
    }
}
