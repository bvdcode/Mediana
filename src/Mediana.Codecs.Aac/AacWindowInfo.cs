// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Aac
{
    internal readonly struct AacWindowInfo(int frequencyIndex, int sequence, int shape, int maxBands, int[] groups)
    {
        private static readonly int[] SingleWindow = [1];

        public int FrequencyIndex { get; } = frequencyIndex;
        public int Sequence { get; } = sequence;
        public int Shape { get; } = shape;
        public int MaxBands { get; } = maxBands;
        public ReadOnlySpan<int> Groups => groups;
        public bool ShortWindow => Sequence == 2;
        public int WindowSize => ShortWindow ? 128 : 1024;
        public ReadOnlySpan<int> Bands => AacBandTables.Get(FrequencyIndex, ShortWindow);

        public static AacWindowInfo Read(ref AacBitReader bits, int frequencyIndex)
        {
            int header = bits.Read(4);
            if ((header & 8) != 0)
            {
                throw new InvalidDataException("The AAC reserved ICS bit must be zero.");
            }
            int sequence = header >> 1;
            int shape = header & 1;
            int maxBands;
            int[] groups;
            if (sequence == 2)
            {
                int fields = bits.Read(11);
                maxBands = fields >> 7;
                groups = ReadGroups(fields & 127);
            }
            else
            {
                int fields = bits.Read(7);
                maxBands = fields >> 1;
                if ((fields & 1) != 0)
                {
                    throw new InvalidDataException("Prediction data is not permitted in an AAC-LC ICS.");
                }
                groups = SingleWindow;
            }
            AacWindowInfo result = new(frequencyIndex, sequence, shape, maxBands, groups);
            if (maxBands >= result.Bands.Length)
            {
                throw new InvalidDataException("The AAC active bands exceed the sampling frequency band table.");
            }
            return result;
        }

        private static int[] ReadGroups(int grouping)
        {
            int[] lengths = new int[8 - BitOperations.PopCount((uint)grouping)];
            int group = 0;
            lengths[0] = 1;
            for (int mask = 64; mask != 0; mask >>= 1)
            {
                if ((grouping & mask) == 0)
                {
                    group++;
                }
                lengths[group]++;
            }
            return lengths;
        }
    }
}
