// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Pcm
{
    internal struct ImaAdpcmPredictor(int sample, int index)
    {
        private static ReadOnlySpan<short> Steps =>
        [
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
            34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
            724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
            3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        ];
        private static ReadOnlySpan<sbyte> IndexDeltas4 => [-1, -1, -1, -1, 2, 4, 6, 8];
        private static ReadOnlySpan<sbyte> IndexDeltas3 => [-1, -1, 1, 2];

        public const int MaximumIndex = 88;
        public int Sample { get; private set; } = sample;
        public int Index { get; private set; } = index;

        private const int IndexBits = 7;
        private const int IndexMask = (1 << IndexBits) - 1;
        private static readonly int[] wave4 = CreateTransitions(4, IndexDeltas4, quickTime: false);
        private static readonly int[] wave3 = CreateTransitions(3, IndexDeltas3, quickTime: false);
        private static readonly int[] apple = CreateTransitions(4, IndexDeltas4, quickTime: true);

        public short DecodeWave4(int code) => Apply(wave4[(Index << 4) | code]);

        public short DecodeWave3(int code) => Apply(wave3[(Index << 3) | code]);

        public short DecodeApple(int code) => Apply(apple[(Index << 4) | code]);

        private short Apply(int transition)
        {
            Index = transition & IndexMask;
            Sample = Math.Clamp(Sample + (transition >> IndexBits), short.MinValue, short.MaxValue);
            return (short)Sample;
        }

        private static int AppleDifference(int magnitude, int step) =>
            (step >> 3) + ((magnitude & 4) != 0 ? step : 0)
            + ((magnitude & 2) != 0 ? step >> 1 : 0) + ((magnitude & 1) != 0 ? step >> 2 : 0);

        private static int[] CreateTransitions(int bits, ReadOnlySpan<sbyte> deltas, bool quickTime)
        {
            int sign = 1 << (bits - 1);
            int[] transitions = new int[Steps.Length << bits];
            for (int index = 0; index < Steps.Length; index++)
            {
                int step = Steps[index];
                for (int magnitude = 0; magnitude < sign; magnitude++)
                {
                    // WAVE rounds the complete product. Apple ima4 truncates each contribution separately.
                    int difference = quickTime
                        ? AppleDifference(magnitude, step)
                        : ((2 * magnitude + 1) * step) >> (bits - 1);
                    int next = Math.Clamp(index + deltas[magnitude], 0, MaximumIndex);
                    int slot = (index << bits) | magnitude;
                    transitions[slot] = (difference << IndexBits) | next;
                    transitions[slot | sign] = (-difference << IndexBits) | next;
                }
            }
            return transitions;
        }
    }
}
