// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcWriter
    {
        public static bool TryWrite(H264BitWriter bits, ReadOnlySpan<int> coefficients, int neighborCount, out int total)
        {
            int maximum = coefficients.Length;
            if (maximum is not (4 or 15 or 16) || neighborCount < -1 || (neighborCount == -1 && maximum != 4))
            {
                throw new ArgumentException("The H.264 residual block configuration is invalid.");
            }
            if (coefficients.ContainsAnyExceptInRange((int)short.MinValue, (int)short.MaxValue))
            {
                throw new ArgumentOutOfRangeException(nameof(coefficients));
            }
            uint nonzero = NonzeroPositions(coefficients);
            total = BitOperations.PopCount(nonzero);
            if (total == 0)
            {
                WriteToken(bits, neighborCount, 0, 0);
                return true;
            }
            int last = BitOperations.Log2(nonzero);
            uint remaining = nonzero;
            int trailing = 0;
            uint signs = 0;
            for (; trailing < Math.Min(3, total); trailing++)
            {
                int position = BitOperations.Log2(remaining);
                int level = coefficients[position];
                if (level is not (-1 or 1))
                {
                    break;
                }
                remaining ^= 1u << position;
                signs = (signs << 1) | ((uint)level >> 31);
            }
            WriteToken(bits, neighborCount, total, trailing);
            if (trailing != 0)
            {
                bits.WriteBits(signs, trailing);
            }

            int suffixLength = total > 10 && trailing < 3 ? 1 : 0;
            int firstAdjustment = trailing < 3 ? 2 : 0;
            while (remaining != 0)
            {
                int position = BitOperations.Log2(remaining);
                remaining ^= 1u << position;
                int level = coefficients[position];
                int magnitude = Math.Abs(level);
                int code = 2 * magnitude - 2 + (int)((uint)level >> 31) - firstAdjustment;
                if (!TryWriteLevel(bits, code, suffixLength))
                {
                    return false;
                }
                firstAdjustment = 0;
                suffixLength = Math.Max(1, suffixLength);
                if (suffixLength < 6 && magnitude > (3 << (suffixLength - 1)))
                {
                    suffixLength++;
                }
            }
            int zeros = last + 1 - total;
            if (total < maximum)
            {
                H264Vlc table = maximum == 4 ? H264CavlcTables.ChromaZeros[total - 1] : H264CavlcTables.TotalZeros[total - 1];
                table.Write(bits, zeros);
            }
            uint runs = nonzero ^ (1u << last);
            int previous = last;
            while (runs != 0 && zeros != 0)
            {
                int next = BitOperations.Log2(runs);
                runs ^= 1u << next;
                int run = previous - next - 1;
                H264CavlcTables.RunBefore[Math.Min(zeros, 7) - 1].Write(bits, run);
                zeros -= run;
                previous = next;
            }
            return true;
        }

        private static uint NonzeroPositions(ReadOnlySpan<int> coefficients)
        {
            int length = coefficients.Length;
            ref int input = ref MemoryMarshal.GetReference(coefficients);
            if (length > Vector128<int>.Count && Vector256.IsHardwareAccelerated)
            {
                int end = length - Vector256<int>.Count;
                Vector256<int> first = Vector256.LoadUnsafe(ref input);
                Vector256<int> last = Vector256.LoadUnsafe(ref input, (nuint)end);
                uint startZeros = Vector256.Equals(first, Vector256<int>.Zero).ExtractMostSignificantBits();
                uint endZeros = Vector256.Equals(last, Vector256<int>.Zero).ExtractMostSignificantBits();
                return (startZeros | (endZeros << end)) ^ ((1u << length) - 1);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                uint mask = NonzeroMask(Vector128.LoadUnsafe(ref input));
                if (length == Vector128<int>.Count)
                {
                    return mask;
                }
                int end = length - Vector128<int>.Count;
                return mask
                    | (NonzeroMask(Vector128.LoadUnsafe(ref input, 4)) << 4)
                    | (NonzeroMask(Vector128.LoadUnsafe(ref input, 8)) << 8)
                    | (NonzeroMask(Vector128.LoadUnsafe(ref input, (nuint)end)) << end);
            }

            uint result = 0;
            for (int index = 0; index < length; index++)
            {
                if (coefficients[index] != 0)
                {
                    result |= 1u << index;
                }
            }
            return result;
        }

        private static uint NonzeroMask(Vector128<int> levels) =>
            Vector128.Equals(levels, Vector128<int>.Zero).ExtractMostSignificantBits() ^ 15u;

        private static void WriteToken(H264BitWriter bits, int neighborCount, int total, int trailing)
        {
            if (neighborCount >= 8)
            {
                bits.WriteBits((uint)(total == 0 ? 3 : ((total - 1) << 2) | trailing), 6);
                return;
            }
            int table = neighborCount switch { -1 => 3, < 2 => 0, < 4 => 1, _ => 2 };
            H264CavlcTables.CoefficientToken[table].Write(bits, (total << 2) | trailing);
        }

        internal static bool TryWriteLevel(H264BitWriter bits, int code, int suffixLength)
        {
            int prefix = code >> suffixLength;
            int suffixBits = suffixLength;
            int suffix = code & ((1 << suffixLength) - 1);
            if (prefix >= 14)
            {
                if (suffixLength == 0 && code < 30)
                {
                    prefix = 14;
                    suffixBits = 4;
                    suffix = code - 14;
                }
                else if (prefix >= 15)
                {
                    prefix = 15;
                    suffixBits = 12;
                    suffix = code - (15 << suffixLength);
                    if (suffixLength == 0)
                    {
                        suffix -= 15;
                    }
                    if ((uint)suffix >= 4096)
                    {
                        return false;
                    }
                }
            }
            bits.WriteBits((1UL << suffixBits) | (uint)suffix, prefix + 1 + suffixBits);
            return true;
        }
    }
}
