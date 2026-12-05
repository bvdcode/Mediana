// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264Cavlc
    {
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
            coefficients.Clear();
            if (total == 0)
            {
                return 0;
            }
            Span<int> levels = stackalloc int[16];
            H264CavlcLevels.Read(ref bits, levels[..total], trailing, maximumPrefix);
            H264Vlc table = maximum switch
            {
                4 => H264CavlcTables.ChromaZeros[total - 1],
                8 => H264CavlcTables.Chroma422Zeros[total - 1],
                15 or 16 => H264CavlcTables.TotalZeros[total - 1],
                _ => throw new InvalidOperationException()
            };
            int zeros = table.Read(ref bits);
            if (zeros > maximum - total)
            {
                throw new InvalidDataException("The H.264 zero run exceeds the residual block size.");
            }
            int position = total + zeros;
            int index = total;
            while (index > 1 && zeros != 0)
            {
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

        private static int ReadToken(ref H264BitReader bits, int neighborCount)
        {
            if (neighborCount >= 8)
            {
                int code = (int)bits.ReadBits(6);
                if (code == 3)
                {
                    return 0;
                }
                int total = (code >> 2) + 1;
                int trailing = code & 3;
                return (total << 2) | trailing;
            }
            int table = neighborCount switch
            {
                -2 => 4,
                -1 => 3,
                < 2 => 0,
                < 4 => 1,
                _ => 2
            };
            return H264CavlcTables.CoefficientToken[table].Read(ref bits);
        }
    }
}
