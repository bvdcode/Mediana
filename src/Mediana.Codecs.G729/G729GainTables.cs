// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G729
{
    internal static class G729GainTables
    {
        public static ReadOnlySpan<short> FirstStage =>
        [
            1, 1516, 1551, 2425, 1831, 5022, 57, 5404,
            1921, 9291, 3242, 9949, 356, 14756, 2678, 27162
        ];

        public static ReadOnlySpan<short> SecondStage =>
        [
            826, 2005, 1994, 0, 5142, 592, 6160, 2395,
            8091, 4861, 9120, 525, 10573, 2966, 11569, 1196,
            13260, 3256, 14194, 1630, 15132, 4914, 15161, 14276,
            15434, 237, 16112, 3392, 17299, 1861, 18973, 5935
        ];

        public static ReadOnlySpan<short> FirstIndex =>
        [
            5, 1, 7, 4, 2, 0, 6, 3
        ];

        public static ReadOnlySpan<short> SecondIndex =>
        [
            2, 14, 3, 13, 0, 15, 1, 12,
            6, 10, 7, 9, 4, 11, 5, 8
        ];

        public static ReadOnlySpan<short> Prediction =>
        [
            5571, 4751, 2785, 1556
        ];
    }
}
