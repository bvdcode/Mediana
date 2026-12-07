// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1SequenceColor(int BitDepth, bool Monochrome, bool FullRange,
        bool FullChromaWidth, bool FullChromaHeight, int ChromaPosition, bool SeparateUvDeltaQ,
        int Primaries, int Transfer, int Matrix)
    {
        internal static Av1SequenceColor Read(ref Av1BitReader bits, int profile)
        {
            bool highDepth = bits.Flag();
            int depth = highDepth ? 10 : 8;
            if (profile == 2 && highDepth && bits.Flag()) { depth = 12; }
            bool monochrome = profile != 1 && bits.Flag();
            int primaries = 2;
            int transfer = 2;
            int matrix = 2;
            if (bits.Flag())
            {
                primaries = bits.Read(8);
                transfer = bits.Read(8);
                matrix = bits.Read(8);
            }
            bool implicitRgb = !monochrome && primaries == 1 && transfer == 13 && matrix == 0;
            bool fullRange = implicitRgb || bits.Flag();
            bool fullWidth = false;
            bool fullHeight = false;
            if (!monochrome)
            {
                if (implicitRgb)
                {
                    if (profile != 1 && (profile != 2 || depth != 12))
                    {
                        throw new InvalidDataException("The AV1 profile does not permit RGB samples.");
                    }
                    fullWidth = true;
                    fullHeight = true;
                }
                else if (profile == 1)
                {
                    fullWidth = true;
                    fullHeight = true;
                }
                else if (profile == 2)
                {
                    fullWidth = depth == 12 && !bits.Flag();
                    fullHeight = fullWidth || depth != 12 || !bits.Flag();
                }
            }
            if (matrix == 0 && (!fullWidth || !fullHeight))
            {
                throw new InvalidDataException("An AV1 identity matrix requires full-resolution color planes.");
            }
            int position = !monochrome && !fullWidth && !fullHeight ? bits.Read(2) : 0;
            if (position == 3)
            {
                throw new InvalidDataException("The AV1 chroma sample position is reserved.");
            }
            bool separateUv = !monochrome && bits.Flag();
            return new(depth, monochrome, fullRange, fullWidth, fullHeight, position, separateUv, primaries, transfer, matrix);
        }
    }
}
