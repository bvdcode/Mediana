// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Hevc
{
    internal static class HevcSamplePrecision
    {
        public static bool IsSupported(int bitDepth) => bitDepth is 8 or 10 or 12 or 14 or 16;

        public static int PredictionShift(int bitDepth) => Math.Max(2, 14 - bitDepth);
    }
}
