// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal readonly record struct YuvSampleRange(double LumaOffset, double LumaScale, double ChromaOffset, double ChromaScale)
    {
        public static YuvSampleRange Create(ColorRange range, int bitDepth) => Create(range, bitDepth, bitDepth);

        public static YuvSampleRange Create(ColorRange range, int lumaBitDepth, int chromaBitDepth)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(lumaBitDepth, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(lumaBitDepth, 16);
            ArgumentOutOfRangeException.ThrowIfLessThan(chromaBitDepth, 8);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(chromaBitDepth, 16);
            int lumaScale = 1 << (lumaBitDepth - 8);
            int chromaScale = 1 << (chromaBitDepth - 8);
            return range switch
            {
                ColorRange.Limited => new(16 * lumaScale, 219 * lumaScale, 128 * chromaScale, 224 * chromaScale),
                ColorRange.Full => new(0, (1 << lumaBitDepth) - 1, 128 * chromaScale, (1 << chromaBitDepth) - 1),
                ColorRange.Unspecified => throw new NotSupportedException("YCbCr conversion requires an explicit color range."),
                _ => throw new ArgumentOutOfRangeException(nameof(range))
            };
        }

        public (double Y, double Cb, double Cr) Normalize(double luma, double cb, double cr) =>
            ((luma - LumaOffset) / LumaScale, (cb - ChromaOffset) / ChromaScale, (cr - ChromaOffset) / ChromaScale);
    }
}
