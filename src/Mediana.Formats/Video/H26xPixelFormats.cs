// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Formats.Video
{
    internal static class H26xPixelFormats
    {
        private static readonly VideoPixelFormat[] Yuv420 =
        [
            VideoPixelFormat.Yuv420P8, VideoPixelFormat.Yuv420P9, VideoPixelFormat.Yuv420P10,
            Yuv("yuv420p11", 11, 2, 2), VideoPixelFormat.Yuv420P12, Yuv("yuv420p13", 13, 2, 2),
            VideoPixelFormat.Yuv420P14, Yuv("yuv420p15", 15, 2, 2), VideoPixelFormat.Yuv420P16
        ];

        private static readonly VideoPixelFormat[] Yuv422 =
        [
            VideoPixelFormat.Yuv422P8, VideoPixelFormat.Yuv422P9, VideoPixelFormat.Yuv422P10,
            Yuv("yuv422p11", 11, 2, 1), VideoPixelFormat.Yuv422P12, Yuv("yuv422p13", 13, 2, 1),
            VideoPixelFormat.Yuv422P14, Yuv("yuv422p15", 15, 2, 1), VideoPixelFormat.Yuv422P16
        ];

        private static readonly VideoPixelFormat[] Yuv444 =
        [
            VideoPixelFormat.Yuv444P8, VideoPixelFormat.Yuv444P9, VideoPixelFormat.Yuv444P10,
            Yuv("yuv444p11", 11, 1, 1), VideoPixelFormat.Yuv444P12, Yuv("yuv444p13", 13, 1, 1),
            VideoPixelFormat.Yuv444P14, Yuv("yuv444p15", 15, 1, 1), VideoPixelFormat.Yuv444P16
        ];

        private static readonly VideoPixelFormat[] Gbr =
        [
            VideoPixelFormat.GbrP8, VideoPixelFormat.GbrP9, VideoPixelFormat.GbrP10,
            new PlanarVideoPixelFormat("gbrp11", PlanarColorModel.Gbr, 11), VideoPixelFormat.GbrP12,
            new PlanarVideoPixelFormat("gbrp13", PlanarColorModel.Gbr, 13), VideoPixelFormat.GbrP14,
            new PlanarVideoPixelFormat("gbrp15", PlanarColorModel.Gbr, 15), VideoPixelFormat.GbrP16
        ];

        public static VideoPixelFormat? Uniform(int chromaFormat, int bitDepth, int? matrixCoefficients)
        {
            if (bitDepth is < 8 or > 16)
            {
                return null;
            }
            int index = bitDepth - 8;
            return chromaFormat switch
            {
                0 => VideoPixelFormat.GetGray(bitDepth),
                1 => Yuv420[index],
                2 => Yuv422[index],
                3 when matrixCoefficients == 0 => Gbr[index],
                3 => Yuv444[index],
                _ => null
            };
        }

        private static PlanarVideoPixelFormat Yuv(string name, int depth, int horizontal, int vertical) =>
            new(name, PlanarColorModel.Yuv, depth, horizontal, vertical);
    }
}
