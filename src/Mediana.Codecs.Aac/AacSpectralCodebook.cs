// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Aac
{
    internal class AacSpectralCodebook
    {
        private static readonly AacSpectralCodebook SignedQuads = new(4, 3, 1, true);
        private static readonly AacSpectralCodebook UnsignedQuads = new(4, 3, 0, false);
        private static readonly AacSpectralCodebook SignedPairs = new(2, 9, 4, true);
        private static readonly AacSpectralCodebook SmallPairs = new(2, 8, 0, false);
        private static readonly AacSpectralCodebook LargePairs = new(2, 13, 0, false);
        private static readonly AacSpectralCodebook EscapePairs = new(2, 17, 0, false);
        private readonly int radix;
        private readonly int offset;

        private AacSpectralCodebook(int dimensions, int radix, int offset, bool signed)
        {
            Dimensions = dimensions;
            this.radix = radix;
            this.offset = offset;
            Signed = signed;
        }

        public int Dimensions { get; }
        public bool Signed { get; }
        public int MaximumSymbolMagnitude => radix - offset - 1;

        public int Symbol(ReadOnlySpan<int> values)
        {
            int symbol = 0;
            for (int index = 0; index < Dimensions; index++)
            {
                int value = Signed ? values[index] : Math.Abs(values[index]);
                if (ReferenceEquals(this, EscapePairs))
                {
                    value = Math.Min(value, 16);
                }
                value += offset;
                if ((uint)value >= (uint)radix)
                {
                    return -1;
                }
                symbol = symbol * radix + value;
            }
            return symbol;
        }

        public int Unpack(int symbol, Span<int> tuple)
        {
            int signs = 0;
            for (int i = Dimensions - 1; i >= 0; i--)
            {
                int value = symbol % radix - offset;
                tuple[i] = value;
                symbol /= radix;
                if (!Signed && value != 0)
                {
                    signs++;
                }
            }
            return signs;
        }

        public static AacSpectralCodebook Get(int codebook) => codebook switch
        {
            1 or 2 => SignedQuads,
            3 or 4 => UnsignedQuads,
            5 or 6 => SignedPairs,
            7 or 8 => SmallPairs,
            9 or 10 => LargePairs,
            11 => EscapePairs,
            _ => throw new ArgumentOutOfRangeException(nameof(codebook))
        };
    }
}
