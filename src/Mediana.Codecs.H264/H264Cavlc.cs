// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264Cavlc
    {
        private const int RunLookupBits = 3;
        private const int RunLookupSize = 1 << RunLookupBits;
        private static readonly int[] RunPrefixes = CreateRunPrefixes();

        public static int Read(ref H264BitReader bits, scoped Span<int> coefficients, int neighborCount,
            int maximumPrefix = 19)
        {
            int maximum = coefficients.Length;
            if (maximum is not (4 or 8 or 15 or 16) || neighborCount < -2 ||
                (neighborCount < 0 && maximum != -neighborCount * 4) ||
                (neighborCount >= 0 && maximum is 4 or 8))
            {
                throw new ArgumentException("The H.264 residual block configuration is invalid.");
            }
            if (Ssse3.IsSupported && maximum >= 15 && maximumPrefix >= 8 && TryReadDirect(ref bits, coefficients, neighborCount, out int direct))
            {
                return direct;
            }
            int token = ReadToken(ref bits, neighborCount);
            int total = token >> 2;
            int trailing = token & 3;
            if (total > maximum || trailing > total)
            {
                throw new InvalidDataException("The H.264 coefficient count exceeds the residual block size.");
            }
            if (total == maximum)
            {
                H264CavlcLevels.Read(ref bits, coefficients, trailing, maximumPrefix);
                return total;
            }
            if (total == 0)
            {
                coefficients.Clear();
                return 0;
            }
            Span<int> levels = stackalloc int[16];
            H264CavlcLevels.Read(ref bits, levels[..total], trailing, maximumPrefix);
            int zeros = ZerosTable(maximum, total).Read(ref bits);
            if (zeros > maximum - total)
            {
                throw new InvalidDataException("The H.264 zero run exceeds the residual block size.");
            }
            if (Ssse3.IsSupported && maximum >= 15 && zeros != 0)
            {
                H264CavlcRunPlacement.Place(ref bits, levels, coefficients, total, zeros);
                return total;
            }
            coefficients.Clear();
            int position = total + zeros;
            int index = total;
            while (index > 1 && zeros != 0)
            {
                ulong window = bits.PeekBitWindow(RunLookupBits, out int buffered);
                int available = buffered;
                while (index > 1 && zeros != 0 && available >= RunLookupBits)
                {
                    int entry = RunPrefixes[(zeros << RunLookupBits) + (int)(window >> (64 - RunLookupBits))];
                    if (entry <= 0)
                    {
                        break;
                    }
                    int length = entry & H264Vlc.LengthMask;
                    // With seven or more zeros left, the three-bit codes cover runs of zero through six.
                    int shortRun = entry >> H264Vlc.LengthBits;
                    coefficients[--position] = levels[--index];
                    position -= shortRun;
                    zeros -= shortRun;
                    window <<= length;
                    available -= length;
                }
                bits.ConsumeVlcPrefix(buffered - available);
                if (index == 1 || zeros == 0)
                {
                    break;
                }
                coefficients[--position] = levels[--index];
                int run = H264CavlcTables.RunBefore[Math.Min(zeros, 7) - 1].Read(ref bits);
                if (run > zeros)
                {
                    throw new InvalidDataException("The H.264 coefficient run exceeds the remaining zeros.");
                }
                position -= run;
                zeros -= run;
            }
            levels[..index].CopyTo(coefficients[(position - index)..]);
            return total;
        }

        private static bool TryReadDirect(ref H264BitReader bits, scoped Span<int> coefficients, int neighborCount, out int total)
        {
            total = 0;
            if (!bits.TryOpenCavlcWindow(out ReadOnlySpan<byte> source, out int start, out int prefix))
            {
                return false;
            }
            H264CavlcDirectWindow window = new(source, prefix);
            total = ReadDirectBlock(ref window, coefficients, neighborCount);
            if (total < 0)
            {
                bits.DeferCavlcWindow(start);
                return false;
            }
            window.Commit(ref bits, start);
            return true;
        }

        private static int ReadDirectBlock(scoped ref H264CavlcDirectWindow window, scoped Span<int> coefficients, int neighborCount)
        {
            int token = neighborCount >= 8 ? DecodeFixedToken(window.Read(6)) : TokenTable(neighborCount).ReadDirect(ref window);
            int total = token >> 2;
            int trailing = token & 3;
            if ((uint)total > (uint)coefficients.Length || trailing > total)
            {
                return -1;
            }
            if (total == 0)
            {
                coefficients.Clear();
            }
            else if (total == coefficients.Length)
            {
                if (!H264CavlcLevels.ReadDirect(ref window, coefficients, trailing))
                {
                    return -1;
                }
            }
            else
            {
                Span<int> levels = stackalloc int[16];
                if (!H264CavlcLevels.ReadDirect(ref window, levels[..total], trailing))
                {
                    return -1;
                }
                int zeros = ZerosTable(coefficients.Length, total).ReadDirect(ref window);
                if ((uint)zeros > (uint)(coefficients.Length - total) ||
                    !H264CavlcRunPlacement.PlaceDirect(ref window, levels, coefficients, total, zeros))
                {
                    return -1;
                }
            }
            return total;
        }

        private static int[] CreateRunPrefixes()
        {
            int[] prefixes = new int[16 * RunLookupSize];
            int[][] tables = H264CavlcTables.RunBefore.Select(table => table.BuildPrefixTable(RunLookupBits)).ToArray();
            for (int zeros = 1; zeros < 16; zeros++)
            {
                tables[Math.Min(zeros, 7) - 1].CopyTo(prefixes, zeros * RunLookupSize);
            }
            return prefixes;
        }

        private static int ReadToken(ref H264BitReader bits, int neighborCount) => neighborCount >= 8
            ? DecodeFixedToken((int)bits.ReadBits(6))
            : TokenTable(neighborCount).Read(ref bits);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int DecodeFixedToken(int code) => code == 3 ? 0 : code + 4;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static H264Vlc ZerosTable(int maximum, int total) => maximum switch
        {
            4 => H264CavlcTables.ChromaZeros[total - 1],
            8 => H264CavlcTables.Chroma422Zeros[total - 1],
            15 or 16 => H264CavlcTables.TotalZeros[total - 1],
            _ => throw new InvalidOperationException()
        };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static H264Vlc TokenTable(int neighborCount)
        {
            int table = neighborCount switch
            {
                -2 => 4,
                -1 => 3,
                < 2 => 0,
                < 4 => 1,
                _ => 2
            };
            return H264CavlcTables.CoefficientToken[table];
        }
    }
}
