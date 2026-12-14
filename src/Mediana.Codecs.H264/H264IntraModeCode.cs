// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264IntraModeCode(byte Remainder)
    {
        internal static H264IntraModeCode UsePrediction => new(byte.MaxValue);

        internal int Resolve(int predicted)
        {
            if (Remainder == byte.MaxValue)
            {
                return predicted;
            }
            return Remainder < predicted ? Remainder : Remainder + 1;
        }
    }
}
