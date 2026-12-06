// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcLevels
    {
        private const int LookupBits = 9;
        private const int LookupSize = 1 << LookupBits;
        private const int SuffixCount = 7;
        private const int AdjustedSuffixCount = 2;
        private const int SuffixOffsetMask = 7 << LookupBits;
        private const int LevelShift = LookupBits + 3;
        private static readonly int[] Levels = CreateLevels();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool ReadDirect(ref H264CavlcDirectWindow window, scoped Span<short> levels, int trailing)
        {
            int remaining = levels.Length;
            if (trailing != 0)
            {
                window.Ensure(trailing);
                int signs = window.Read(trailing);
                for (int index = remaining - trailing; index < remaining; index++)
                {
                    levels[index] = (short)(1 - ((signs & 1) << 1));
                    signs >>= 1;
                }
                remaining -= trailing;
            }
            int offset = trailing < 3 ? (SuffixCount + (levels.Length > 10 ? 1 : 0)) * LookupSize : 0;
            ref int table = ref MemoryMarshal.GetArrayDataReference(Levels);
            while (remaining != 0)
            {
                window.Ensure(LookupBits);
                ulong value = window.Value;
                int available = window.Available;
                do
                {
                    // Initial and decoded offsets select a row of LookupSize entries.
                    int packed = Unsafe.Add(ref table, offset + (int)(value >> (64 - LookupBits)));
                    if (packed == 0)
                    {
                        return false;
                    }
                    levels[--remaining] = (short)(packed >> LevelShift);
                    int length = packed & 15;
                    value <<= length;
                    available -= length;
                    offset = packed & SuffixOffsetMask;
                }
                while (remaining != 0 && available >= LookupBits);
                window.Value = value;
                window.Available = available;
            }
            return true;
        }

        public static void Read(ref H264BitReader bits, scoped Span<int> levels, int trailing, int maximumPrefix)
        {
            Debug.Assert(maximumPrefix >= LookupBits - 1);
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

            int initialOffset = levels.Length > 10 && trailing < 3 ? LookupSize : 0;
            int adjustment = trailing < 3 ? 2 : 0;
            (int level, int offset) = ReadLevel(ref bits, initialOffset, adjustment, maximumPrefix);
            levels[--remaining] = level;
            while (remaining > 0)
            {
                ulong window = bits.PeekBitWindow(LookupBits, out int buffered);
                int available = buffered;
                while (remaining > 0 && available >= LookupBits)
                {
                    int lookahead = (int)(window >> (64 - LookupBits));
                    int packed = Levels[offset + lookahead];
                    int length = packed & 15;
                    if (length == 0)
                    {
                        break;
                    }
                    levels[--remaining] = packed >> LevelShift;
                    offset = packed & SuffixOffsetMask;
                    window <<= length;
                    available -= length;
                }
                bits.ConsumeVlcPrefix(buffered - available);
                if (remaining == 0)
                {
                    break;
                }
                (level, offset) = ReadLevel(ref bits, offset, 0, maximumPrefix);
                levels[--remaining] = level;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (int Level, int Offset) ReadLevel(ref H264BitReader bits, int offset, int adjustment, int maximumPrefix)
        {
            int index = offset + (adjustment == 0 ? 0 : SuffixCount * LookupSize);
            int packed = Levels[index + bits.PeekVlcPrefix(LookupBits, out int available)];
            int length = packed & 15;
            if ((uint)(length - 1) < (uint)available)
            {
                bits.ConsumeVlcPrefix(length);
                return (packed >> LevelShift, packed & SuffixOffsetMask);
            }
            (int level, int suffix) = ReadLongLevel(ref bits, offset >> LookupBits, adjustment, maximumPrefix);
            return (level, suffix << LookupBits);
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

        private static int[] CreateLevels()
        {
            int[] table = new int[(SuffixCount + AdjustedSuffixCount) * LookupSize];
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
                        table[start + bits] = (level << LevelShift) | (NextSuffix(suffix, level) << LookupBits) | length;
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
