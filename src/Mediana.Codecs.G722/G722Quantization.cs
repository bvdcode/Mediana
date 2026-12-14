// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G722
{
    internal static class G722Quantization
    {
        private static ReadOnlySpan<short> LowThresholds =>
        [
            35, 72, 110, 150, 190, 233, 276, 323, 370, 422, 473, 530, 587, 650, 714,
            786, 858, 940, 1023, 1121, 1219, 1339, 1458, 1612, 1765, 1980, 2195, 2557, 2919
        ];

        public static ReadOnlySpan<short> Low4 =>
        [0, -2557, -1612, -1121, -786, -530, -323, -150, 2557, 1612, 1121, 786, 530, 323, 150, 0];

        public static ReadOnlySpan<short> Low5 =>
        [
            -35, -35, -2919, -2195, -1765, -1458, -1219, -1023, -858, -714, -587, -473, -370, -276, -190, -110,
            2919, 2195, 1765, 1458, 1219, 1023, 858, 714, 587, 473, 370, 276, 190, 110, 35, -35
        ];

        public static ReadOnlySpan<short> Low6 =>
        [
            -17, -17, -17, -17, -3101, -2738, -2376, -2088, -1873, -1689, -1535, -1399, -1279, -1170, -1072, -982,
            -899, -822, -750, -682, -618, -558, -501, -447, -396, -347, -300, -254, -211, -170, -130, -91,
            3101, 2738, 2376, 2088, 1873, 1689, 1535, 1399, 1279, 1170, 1072, 982, 899, 822, 750, 682,
            618, 558, 501, 447, 396, 347, 300, 254, 211, 170, 130, 91, 54, 17, -54, -17
        ];

        public static ReadOnlySpan<short> High2 => [-926, -202, 926, 202];

        public static ReadOnlySpan<short> LowLogSteps =>
        [-60, 3042, 1198, 538, 334, 172, 58, -30, 3042, 1198, 538, 334, 172, 58, -30, -60];

        public static ReadOnlySpan<short> LogToLinear =>
        [
            2048, 2093, 2139, 2186, 2233, 2282, 2332, 2383, 2435, 2489, 2543, 2599, 2656, 2714, 2774, 2834,
            2896, 2960, 3025, 3091, 3158, 3228, 3298, 3371, 3444, 3520, 3597, 3676, 3756, 3838, 3922, 4008
        ];

        public static int EncodeLow(int difference, int scale)
        {
            ReadOnlySpan<short> thresholds = LowThresholds;
            int magnitude = (difference ^ (difference >> 31)) + 1;
            int target = magnitude << 10;
            int first = 0;
            int last = thresholds.Length;
            while (first < last)
            {
                int middle = (first + last) / 2;
                if (target > thresholds[middle] * scale)
                {
                    first = middle + 1;
                }
                else
                {
                    last = middle;
                }
            }
            return (difference < 0 ? (first < 2 ? 63 : 33) : 61) - first;
        }

        public static int EncodeHigh(int difference, int scale)
        {
            int magnitude = difference ^ (difference >> 31);
            int signBit = difference < 0 ? 0 : 2;
            return signBit + (magnitude < (564 * scale >> 10) ? 1 : 0);
        }
    }
}
