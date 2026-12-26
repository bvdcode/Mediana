// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly struct Av1WienerParameters
    {
        internal readonly int FirstRound;
        internal readonly int SecondRound;
        internal readonly int FirstBias;
        internal readonly int SecondBias;
        internal readonly int Offset;
        internal readonly int Limit;
        internal readonly int Maximum;
        internal readonly int CenterX;
        internal readonly int CenterY;

        internal Av1WienerParameters(Av1RestorationUnit unit, int bitDepth)
        {
            FirstRound = bitDepth switch
            {
                8 or 10 => 3,
                12 => 5,
                _ => throw new ArgumentOutOfRangeException(nameof(bitDepth))
            };
            SecondRound = 14 - FirstRound;
            FirstBias = 1 << (FirstRound - 1);
            SecondBias = 1 << (SecondRound - 1);
            Offset = 1 << (bitDepth + 6 - FirstRound);
            Limit = (1 << (bitDepth + 8 - FirstRound)) - 1 - Offset;
            Maximum = (1 << bitDepth) - 1;
            CenterX = 128 - 2 * (unit.H0 + unit.H1 + unit.H2);
            CenterY = 128 - 2 * (unit.V0 + unit.V1 + unit.V2);
        }
    }
}
