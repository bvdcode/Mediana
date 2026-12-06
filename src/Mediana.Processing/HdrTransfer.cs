// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Processing
{
    internal static class HdrTransfer
    {
        private const int Intervals = 4096;
        internal const double PqPeakLuminance = 10000;
        private const double PqM1 = 2610.0 / 16384;
        private const double PqM2 = 2523.0 / 32;
        private const double PqC1 = 3424.0 / 4096;
        private const double PqC2 = 2413.0 / 128;
        private const double PqC3 = 2392.0 / 128;
        private const double HlgA = 0.17883277;
        private const double HlgB = 1 - 4 * HlgA;
        private static readonly double HlgC = 0.5 - HlgA * Math.Log(4 * HlgA);
        private static readonly Lazy<double[]> PqTable = new(() => Create(DecodePq));
        private static readonly Lazy<double[]> HlgTable = new(() => Create(DecodeHlg));

        public static double[] Pq => PqTable.Value;
        public static double[] Hlg => HlgTable.Value;

        internal static double EncodeNormalizedPq(double linear)
        {
            double power = Math.Pow(Math.Clamp(linear, 0, 1), PqM1);
            return Math.Pow((PqC1 + PqC2 * power) / (1 + PqC3 * power), PqM2);
        }

        internal static double EncodeHlg(double linear)
        {
            double value = Math.Clamp(linear, 0, 1);
            return value <= 1.0 / 12 ? Math.Sqrt(3 * value) : HlgA * Math.Log(12 * value - HlgB) + HlgC;
        }

        public static double Sample(double[] table, double value)
        {
            double coordinate = Math.Clamp(value, 0, 1) * Intervals;
            int index = Math.Min((int)coordinate, Intervals - 1);
            return table[index] + (table[index + 1] - table[index]) * (coordinate - index);
        }

        private static double[] Create(Func<double, double> decode)
        {
            double[] table = new double[Intervals + 1];
            for (int index = 0; index <= Intervals; index++) { table[index] = decode((double)index / Intervals); }
            return table;
        }

        // Rec. ITU-R BT.2100-3, Tables 4 and 5: PQ EOTF in cd/m² and inverse HLG OETF in scene light.
        private static double DecodePq(double value)
        {
            double power = Math.Pow(value, 1 / PqM2);
            return PqPeakLuminance * Math.Pow(Math.Max(power - PqC1, 0) / (PqC2 - PqC3 * power), 1 / PqM1);
        }

        private static double DecodeHlg(double value)
        {
            return value <= 0.5 ? value * value / 3 : (Math.Exp((value - HlgC) / HlgA) + HlgB) / 12;
        }
    }
}
