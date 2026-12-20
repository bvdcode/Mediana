// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static partial class AacSbrHighFrequency
    {
        private const int LowPairs = 16;
        private const int HighPairs = 32;

        private static void GeneratePair(ReadOnlySpan<Complex> low, Span<Complex> high, ReadOnlySpan<Complex> first,
            ReadOnlySpan<Complex> second, double gain, int start, int end)
        {
            ReadOnlySpan<Vector256<double>> input = MemoryMarshal.Cast<Complex, Vector256<double>>(low);
            Span<Vector256<double>> output = MemoryMarshal.Cast<Complex, Vector256<double>>(high);
            Vector256<double> a = MemoryMarshal.Cast<Complex, Vector256<double>>(first)[0] * gain;
            Vector256<double> b = MemoryMarshal.Cast<Complex, Vector256<double>>(second)[0] * (gain * gain);
            Vector256<double> older = input[(start - 2) * LowPairs];
            Vector256<double> previous = input[(start - 1) * LowPairs];
            for (int slot = start; slot < end; slot++)
            {
                Vector256<double> current = input[slot * LowPairs];
                output[slot * HighPairs] = current + AacFourier.RotateAvx(previous, a) + AacFourier.RotateAvx(older, b);
                older = previous;
                previous = current;
            }
        }

        private static void PredictPair(ReadOnlySpan<Complex> low, Span<Complex> first, Span<Complex> second)
        {
            ReadOnlySpan<Vector256<double>> samples = MemoryMarshal.Cast<Complex, Vector256<double>>(low);
            Vector256<double> r01 = Vector256<double>.Zero;
            Vector256<double> r02 = Vector256<double>.Zero;
            Vector256<double> r12 = Vector256<double>.Zero;
            Vector256<double> r11 = Vector256<double>.Zero;
            Vector256<double> r22 = Vector256<double>.Zero;
            Vector256<double> conjugate = Vector256.Create(0.0, -0.0, 0.0, -0.0);
            Vector256<double> older = samples[0];
            Vector256<double> previous = samples[LowPairs];
            Vector256<double> product = AacFourier.RotateAvx(previous, older ^ conjugate);
            Vector256<double> energy = Energy(older);
            for (int slot = 2; slot < 40; slot++)
            {
                Vector256<double> current = samples[slot * LowPairs];
                r12 += product;
                r22 += energy;
                product = AacFourier.RotateAvx(current, previous ^ conjugate);
                energy = Energy(previous);
                r01 += product;
                r02 += AacFourier.RotateAvx(current, older ^ conjugate);
                r11 += energy;
                older = previous;
                previous = current;
            }
            Solve(new(r01[0], r01[1]), new(r02[0], r02[1]), new(r12[0], r12[1]), r11[0], r22[0], out first[0], out second[0]);
            Solve(new(r01[2], r01[3]), new(r02[2], r02[3]), new(r12[2], r12[3]), r11[2], r22[2], out first[1], out second[1]);
        }

        private static Vector256<double> Energy(Vector256<double> sample)
        {
            Vector256<double> squares = sample * sample;
            return squares + Avx.Permute(squares, 0b0101);
        }
    }
}
