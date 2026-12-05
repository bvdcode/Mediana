// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcLevels
    {
        private const int LookupBits = 9;
        private const int LookupSize = 1 << LookupBits;
        private const int SuffixCount = 7;
        private const int AdjustedSuffixCount = 2;
        private static readonly short[] Levels = CreateLevels();

        public static void Read(ref H264BitReader bits, scoped Span<int> levels, int trailing, int maximumPrefix)
        {
            int remaining = levels.Length;
            int signs = (int)bits.ReadBits(trailing);
            for (int index = trailing - 1; index >= 0; index--)
            {
                levels[--remaining] = 1 - (((signs >> index) & 1) << 1);
            }
            if (remaining == 0)
            {
                return;
            }

            int suffix = levels.Length > 10 && trailing < 3 ? 1 : 0;
            int adjustment = trailing < 3 ? 2 : 0;
            (int level, suffix) = ReadLevel(ref bits, suffix, adjustment, maximumPrefix);
            levels[--remaining] = level;
            while (remaining > 0)
            {
                (level, suffix) = ReadLevel(ref bits, suffix, 0, maximumPrefix);
                levels[--remaining] = level;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (int Level, int Suffix) ReadLevel(ref H264BitReader bits, int suffix, int adjustment, int maximumPrefix)
        {
            int index = (suffix + (adjustment == 0 ? 0 : SuffixCount)) * LookupSize;
            int packed = Levels[index + bits.PeekVlcPrefix(LookupBits, out int available)];
            int length = packed & 15;
            if ((uint)(length - 1) < (uint)available && length - suffix - 1 <= maximumPrefix)
            {
                bits.ConsumeVlcPrefix(length);
                return (packed >> 8, (packed >> 4) & 7);
            }
            return ReadLongLevel(ref bits, suffix, adjustment, maximumPrefix);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (int Level, int Suffix) ReadLongLevel(ref H264BitReader bits, int suffix, int adjustment, int maximumPrefix)
        {
            int prefix = bits.ReadZeroPrefix(maximumPrefix, "The H.264 coefficient level prefix exceeds the permitted range.");
            int size = prefix switch
            {
                14 when suffix == 0 => 4,
                >= 15 => prefix - 3,
                _ => suffix
            };
            int code = (Math.Min(15, prefix) << suffix) + (int)bits.ReadBits(size) + adjustment;
            if (prefix >= 15 && suffix == 0)
            {
                code += 15;
            }
            if (prefix >= 16)
            {
                code += (1 << (prefix - 3)) - 4096;
            }
            int level = SignedLevel(code);
            return (level, NextSuffix(suffix, level));
        }

        private static short[] CreateLevels()
        {
            short[] table = new short[(SuffixCount + AdjustedSuffixCount) * LookupSize];
            for (int adjustment = 0; adjustment <= 1; adjustment++)
            {
                int suffixCount = adjustment == 0 ? SuffixCount : AdjustedSuffixCount;
                for (int suffix = 0; suffix < suffixCount; suffix++)
                {
                    int start = (adjustment * SuffixCount + suffix) * LookupSize;
                    for (int bits = 1; bits < LookupSize; bits++)
                    {
                        int prefix = BitOperations.LeadingZeroCount((uint)bits) - (32 - LookupBits);
                        int length = prefix + 1 + suffix;
                        if (length > LookupBits)
                        {
                            continue;
                        }
                        int code = (prefix << suffix) + ((bits >> (LookupBits - length)) & ((1 << suffix) - 1)) + adjustment * 2;
                        int level = SignedLevel(code);
                        // Signed level, next suffix length and number of consumed bits.
                        table[start + bits] = (short)((level << 8) | (NextSuffix(suffix, level) << 4) | length);
                    }
                }
            }
            return table;
        }

        private static int SignedLevel(int code) => (code & 1) == 0 ? (code + 2) >> 1 : (-code - 1) >> 1;

        private static int NextSuffix(int suffix, int level)
        {
            suffix = Math.Max(1, suffix);
            return suffix < 6 && Math.Abs(level) > (3 << (suffix - 1)) ? suffix + 1 : suffix;
        }
    }
}
