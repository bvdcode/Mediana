// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Aac
{
    internal static class AacQuantizer
    {
        public const int MaximumMagnitude = 8191;
        public const int MaximumScale = 255;
        private static readonly double[] SignedValues = CreateSignedValues();
        private static readonly double[] InverseGains = CreateGains(0.25);

        public static double PowerFourThirds(int value) => SignedValues[MaximumMagnitude + value];
        public static double Gain(int scale) => InverseGains[scale];
        public static double Reconstruct(int magnitude, int scale) => PowerFourThirds(magnitude) * Gain(scale);

        private static double[] CreateSignedValues()
        {
            double[] values = new double[2 * MaximumMagnitude + 1];
            for (int index = 1; index <= MaximumMagnitude; index++)
            {
                double magnitude = Math.Pow(index, 4.0 / 3);
                values[MaximumMagnitude + index] = magnitude;
                values[MaximumMagnitude - index] = -magnitude;
            }
            return values;
        }

        internal static double[] CreateGains(double exponent)
        {
            double[] values = new double[MaximumScale + 1];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = Math.Pow(2, exponent * (index - 100));
            }
            return values;
        }
    }
}
