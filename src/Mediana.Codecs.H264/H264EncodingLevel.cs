// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264EncodingLevel
    {
        public const int Idc = 41;
        private const int MacroblockSize = 16;
        private const int MaximumFrameMacroblocks = 8192;
        private const int MaximumDimensionMacroblocks = 256;
        public const int MaximumDimension = MacroblockSize * MaximumDimensionMacroblocks;
        public const int MaximumMacroblocksPerSecond = 245760;
        public const int MaximumFramesPerSecond = 172;

        public static int InMacroblocks(int pixels) => (int)(((long)pixels + MacroblockSize - 1) / MacroblockSize);

        public static bool SupportsPicture(int width, int height) =>
            width <= MaximumDimensionMacroblocks && height <= MaximumDimensionMacroblocks &&
            (long)width * height <= MaximumFrameMacroblocks;

        public static bool SupportsRate(int macroblocks, Int128 pictures, Int128 seconds)
        {
            if (pictures <= long.MaxValue && seconds <= long.MaxValue)
            {
                return pictures * macroblocks <= seconds * MaximumMacroblocksPerSecond &&
                    pictures <= seconds * MaximumFramesPerSecond;
            }
            return (BigInteger)pictures * macroblocks <= (BigInteger)seconds * MaximumMacroblocksPerSecond &&
                (BigInteger)pictures <= (BigInteger)seconds * MaximumFramesPerSecond;
        }

        public static bool SupportsAspectRatio(SampleAspectRatio aspect) =>
            aspect.Numerator <= ushort.MaxValue && aspect.Denominator <= ushort.MaxValue;
    }
}
