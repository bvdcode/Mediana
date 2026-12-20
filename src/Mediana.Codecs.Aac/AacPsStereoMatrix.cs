// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static class AacPsStereoMatrix
    {
        public static void Apply(ReadOnlySpan<Complex> mono, ReadOnlySpan<Complex> diffuse, Span<Complex> leftHybrid,
            Span<Complex> rightHybrid, ReadOnlySpan<sbyte> map, ReadOnlySpan<Complex> previous, ReadOnlySpan<Complex> target,
            double fraction)
        {
            if (Avx.IsSupported)
            {
                ApplyAvx(MemoryMarshal.Cast<Complex, Vector128<double>>(mono), MemoryMarshal.Cast<Complex, Vector128<double>>(diffuse),
                    MemoryMarshal.Cast<Complex, Vector128<double>>(leftHybrid), MemoryMarshal.Cast<Complex, Vector128<double>>(rightHybrid),
                    map, MemoryMarshal.Cast<Complex, Vector128<double>>(previous), MemoryMarshal.Cast<Complex, Vector128<double>>(target), fraction);
                return;
            }
            int band = 0;
            while (band < map.Length)
            {
                sbyte group = map[band];
                int parameter = AacPsDecorrelator.ParameterIndex(group);
                Complex h11 = Interpolate(previous, target, parameter, fraction, group < 0);
                Complex h12 = Interpolate(previous, target, AacPsMixing.MaximumBands + parameter, fraction, group < 0);
                Complex h21 = Interpolate(previous, target, 2 * AacPsMixing.MaximumBands + parameter, fraction, group < 0);
                Complex h22 = Interpolate(previous, target, 3 * AacPsMixing.MaximumBands + parameter, fraction, group < 0);
                do
                {
                    leftHybrid[band] = AacComplex.Multiply(h11, mono[band]) + AacComplex.Multiply(h21, diffuse[band]);
                    rightHybrid[band] = AacComplex.Multiply(h12, mono[band]) + AacComplex.Multiply(h22, diffuse[band]);
                    band++;
                }
                while (band < map.Length && map[band] == group);
            }
        }

        private static Complex Interpolate(ReadOnlySpan<Complex> previous, ReadOnlySpan<Complex> target,
            int index, double fraction, bool conjugate)
        {
            Complex value = previous[index] + AacComplex.Scale(target[index] - previous[index], fraction);
            return conjugate ? Complex.Conjugate(value) : value;
        }

        private static void ApplyAvx(ReadOnlySpan<Vector128<double>> mono, ReadOnlySpan<Vector128<double>> diffuse,
            Span<Vector128<double>> left, Span<Vector128<double>> right, ReadOnlySpan<sbyte> map,
            ReadOnlySpan<Vector128<double>> previous, ReadOnlySpan<Vector128<double>> target, double fraction)
        {
            int band = 0;
            while (band < map.Length)
            {
                sbyte group = map[band];
                int parameter = AacPsDecorrelator.ParameterIndex(group);
                Vector256<double> direct = InterpolatePair(previous, target, parameter, fraction);
                Vector256<double> ambient = InterpolatePair(previous, target, 2 * AacPsMixing.MaximumBands + parameter, fraction);
                if (group < 0)
                {
                    Vector256<double> conjugate = Vector256.Create(0.0, -0.0, 0.0, -0.0);
                    direct ^= conjugate;
                    ambient ^= conjugate;
                }
                do
                {
                    Vector256<double> signal = Vector256.Create(mono[band], mono[band]);
                    Vector256<double> echo = Vector256.Create(diffuse[band], diffuse[band]);
                    Vector256<double> stereo = AacFourier.RotateAvx(signal, direct) + AacFourier.RotateAvx(echo, ambient);
                    left[band] = stereo.GetLower();
                    right[band] = stereo.GetUpper();
                    band++;
                }
                while (band < map.Length && map[band] == group);
            }
        }

        private static Vector256<double> InterpolatePair(ReadOnlySpan<Vector128<double>> previous,
            ReadOnlySpan<Vector128<double>> target, int index, double fraction)
        {
            int right = index + AacPsMixing.MaximumBands;
            Vector256<double> start = Vector256.Create(previous[index], previous[right]);
            Vector256<double> end = Vector256.Create(target[index], target[right]);
            return start + (end - start) * fraction;
        }
    }
}
