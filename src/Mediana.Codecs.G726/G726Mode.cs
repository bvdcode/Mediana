// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.G726
{
    internal class G726Mode(short[] decisionThresholds, G726Level[] levels, int zeroLeak)
    {
        // G.726 sections 4.2.2 through 4.2.5: QUAN, RECONST, FUNCTW and FUNCTF.
        private static readonly G726Mode rate16 = new([261], [new(116, -22, 0), new(365, 439, 7)], 8);
        private static readonly G726Mode rate24 = new([8, 218, 331],
            [new(-2048, -4, 0), new(135, 30, 1), new(273, 137, 2), new(373, 582, 7)], 8);
        private static readonly G726Mode rate32 = new([-124, 80, 178, 246, 300, 349, 400],
            [
                new(-2048, -12, 0), new(4, 18, 0), new(135, 41, 0), new(213, 64, 1),
                new(273, 112, 1), new(323, 198, 1), new(373, 355, 3), new(425, 1122, 7)
            ], 8);
        private static readonly G726Mode rate40 = new(
            [-122, -16, 68, 139, 198, 250, 298, 339, 378, 413, 445, 475, 502, 528, 553],
            [
                new(-2048, 14, 0), new(-66, 14, 0), new(28, 24, 0), new(104, 39, 0),
                new(169, 40, 0), new(224, 41, 1), new(274, 58, 1), new(318, 100, 1),
                new(358, 141, 1), new(395, 179, 1), new(429, 219, 2), new(459, 280, 3),
                new(488, 358, 4), new(514, 440, 5), new(539, 529, 6), new(566, 696, 6)
            ], 9);

        public int SignBit { get; } = levels.Length;
        public int CodeMask { get; } = 2 * levels.Length - 1;
        public int ZeroLeak { get; } = zeroLeak;

        public static G726Mode FromBits(int bits) => bits switch
        {
            2 => rate16,
            3 => rate24,
            4 => rate32,
            5 => rate40,
            _ => throw new ArgumentOutOfRangeException(nameof(bits))
        };

        public G726Level GetLevel(int code, int sign) => levels[(code ^ sign) & (SignBit - 1)];

        public int Quantize(int normalizedDifference, int sign)
        {
            int magnitude = 0;
            while (magnitude < decisionThresholds.Length && normalizedDifference >= decisionThresholds[magnitude])
            {
                magnitude++;
            }

            if (magnitude == 0 && SignBit != 2)
            {
                return CodeMask;
            }
            return (magnitude ^ sign) & CodeMask;
        }
    }
}
