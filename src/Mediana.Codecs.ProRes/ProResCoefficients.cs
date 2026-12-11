// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.ProRes
{
    internal static class ProResCoefficients
    {
        public static void Read(ReadOnlySpan<byte> encoded, Span<int> coefficients, int blocks)
        {
            coefficients.Clear();
            ProResBitReader bits = new(encoded);
            coefficients[0] = Signed(bits.Symbol(ProResCodebook.FirstDc));
            int previousDifference = 3;
            for (int i = 1; i < blocks; i++)
            {
                int symbol = bits.Symbol(ProResCodebook.Dc(Math.Abs(previousDifference)));
                int difference = Signed(symbol) * (previousDifference < 0 ? -1 : 1);
                coefficients[i] = checked(coefficients[i - 1] + difference);
                previousDifference = difference;
            }
            int position = blocks;
            int previousRun = 4;
            int previousLevel = 1;
            while (!bits.EndOfData)
            {
                int run = bits.Symbol(ProResCodebook.Run(previousRun));
                position = checked(position + run);
                if (position >= coefficients.Length)
                {
                    throw new InvalidDataException("The ProRes coefficient run exceeds its slice.");
                }
                int level = bits.Symbol(ProResCodebook.Level(previousLevel));
                coefficients[position++] = (level + 1) * (bits.Read(1) == 0 ? 1 : -1);
                previousRun = run;
                previousLevel = level;
            }
        }

        internal static int Write(Span<byte> encoded, ReadOnlySpan<int> coefficients, int blocks)
        {
            MsbBitWriter bits = new(encoded);
            ProResCodebook.FirstDc.Write(ref bits, Unsigned(coefficients[0]));
            int previousDifference = 3;
            for (int block = 1; block < blocks; block++)
            {
                int difference = coefficients[block] - coefficients[block - 1];
                int symbol = Unsigned(previousDifference < 0 ? -difference : difference);
                ProResCodebook.Dc(Math.Abs(previousDifference)).Write(ref bits, symbol);
                previousDifference = difference;
            }
            int previousRun = 4;
            int previousLevel = 1;
            int lastPosition = blocks - 1;
            for (int position = blocks; position < coefficients.Length; position++)
            {
                int coefficient = coefficients[position];
                if (coefficient == 0) { continue; }
                int run = position - lastPosition - 1;
                int level = Math.Abs(coefficient) - 1;
                ProResCodebook.Run(previousRun).Write(ref bits, run);
                ProResCodebook.Level(previousLevel).Write(ref bits, level);
                bits.Write(coefficient < 0 ? 1u : 0u, 1);
                previousRun = run;
                previousLevel = level;
                lastPosition = position;
            }
            int length = bits.FinishByteAligned();
            return length != 0 ? length : throw new InvalidOperationException("The ProRes coefficients exceed the slice workspace.");
        }

        private static int Signed(int symbol) => (symbol >> 1) ^ -(symbol & 1);
        private static int Unsigned(int value) => (value << 1) ^ (value >> 31);
    }
}
