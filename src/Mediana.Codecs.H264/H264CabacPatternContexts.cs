// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264CabacPatternContexts
    {
        public static int TopLeftLuma(int left, int top) =>
            73 + ((~left >> 1) & 1) + ((~top >> 1) & 2);

        public static int TopRightLuma(int top, int current) =>
            73 + (~current & 1) + ((~top >> 2) & 2);

        public static int BottomLeftLuma(int left, int current) =>
            73 + ((~left >> 3) & 1) + ((~current & 1) << 1);

        public static int BottomRightLuma(int current) =>
            73 + ((~current >> 2) & 1) + (~current & 2);

        public static int ChromaPresent(int left, int top) =>
            77 + ((left >> 4) != 0 ? 1 : 0) + ((top >> 4) != 0 ? 2 : 0);

        public static int ChromaAc(int left, int top) =>
            81 + ((left >> 4) == 2 ? 1 : 0) + ((top >> 4) == 2 ? 2 : 0);
    }
}
