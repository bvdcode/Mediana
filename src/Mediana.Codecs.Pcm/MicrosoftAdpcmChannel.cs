// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Pcm
{
    internal struct MicrosoftAdpcmChannel(int firstCoefficient, int secondCoefficient, int initialDelta,
        short firstSample, short secondSample)
    {
        private const int FractionBits = 8;
        private const int CoefficientScale = 1 << FractionBits;
        private const int MinimumDelta = 16;
        private const int MaximumDelta = int.MaxValue / 768;
        private static ReadOnlySpan<ushort> Adaptation => [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];
        private int delta = initialDelta;
        private int previous = secondSample;
        private int preceding = firstSample;

        public short Decode(int code)
        {
            int error = (code ^ 8) - 8;
            int estimate = firstCoefficient == CoefficientScale && secondCoefficient == 0
                ? previous
                : (int)(((long)previous * firstCoefficient + (long)preceding * secondCoefficient) / CoefficientScale);
            int sample = Math.Clamp(estimate + error * delta, short.MinValue, short.MaxValue);
            preceding = previous;
            previous = sample;
            delta = Math.Clamp(delta * Adaptation[code] >> FractionBits, MinimumDelta, MaximumDelta);
            return (short)sample;
        }
    }
}
