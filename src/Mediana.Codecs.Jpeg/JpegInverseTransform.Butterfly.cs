// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Jpeg
{
    internal readonly ref partial struct JpegInverseTransform
    {
        // Mirrored rows share even terms and negate odd terms. Resolve rounding boundaries
        // in the original summation order. The guard covers both dot products, including
        // cosine asymmetry, at the maximum dequantized magnitude (2048 * 65535).
        private const double RoundingGuard = 1.0 / 16384;

        // The first row of the orthonormal IDCT fixes the rotations for both passes.
        // C0 = sqrt(1/8), Ck = cos(k * pi/16) / 2 for k > 0. C4 equals C0.
        private const double C0 = 0.3535533905932738;
        private const double C1 = 0.4903926402016152;
        private const double C2 = 0.46193976625564337;
        private const double C3 = 0.4157348061512726;
        private const double C5 = 0.27778511650980114;
        private const double C6 = 0.19134171618254492;
        private const double C7 = 0.09754516100806417;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transform(Vector<double> x0, Vector<double> x1, Vector<double> x2, Vector<double> x3,
            Vector<double> x4, Vector<double> x5, Vector<double> x6, Vector<double> x7,
            out Vector<double> r0, out Vector<double> r1, out Vector<double> r2, out Vector<double> r3,
            out Vector<double> r4, out Vector<double> r5, out Vector<double> r6, out Vector<double> r7)
        {
            Vector<double> sum = (x0 + x4) * C0;
            Vector<double> difference = (x0 - x4) * C0;
            Vector<double> even0 = Vector.MultiplyAddEstimate(x2, new Vector<double>(C2), x6 * C6);
            Vector<double> even1 = Vector.MultiplyAddEstimate(x2, new Vector<double>(C6), x6 * -C2);
            Vector<double> odd0 = Dot(x1, x3, x5, x7, C1, C3, C5, C7);
            Vector<double> odd1 = Dot(x1, x3, x5, x7, C3, -C7, -C1, -C5);
            Vector<double> odd2 = Dot(x1, x3, x5, x7, C5, -C1, C7, C3);
            Vector<double> odd3 = Dot(x1, x3, x5, x7, C7, -C5, C3, -C1);
            r0 = sum + even0 + odd0;
            r7 = sum + even0 - odd0;
            r1 = difference + even1 + odd1;
            r6 = difference + even1 - odd1;
            r2 = difference - even1 + odd2;
            r5 = difference - even1 - odd2;
            r3 = sum - even0 + odd3;
            r4 = sum - even0 - odd3;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<double> Dot(Vector<double> a, Vector<double> b, Vector<double> c, Vector<double> d,
            double wa, double wb, double wc, double wd)
        {
            Vector<double> value = Vector.MultiplyAddEstimate(a, new Vector<double>(wa), b * wb);
            value = Vector.MultiplyAddEstimate(c, new Vector<double>(wc), value);
            return Vector.MultiplyAddEstimate(d, new Vector<double>(wd), value);
        }
    }
}
