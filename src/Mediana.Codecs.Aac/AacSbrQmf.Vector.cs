// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal partial class AacSbrQmf
    {
        private static Vector256<double> Conjugation => Vector256.Create(0.0, -0.0, 0.0, -0.0);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> DuplicateLow(Vector256<double> value)
        {
            if (Avx2.IsSupported)
            {
                return Avx2.Permute4x64(value, 0x50);
            }
            return Vector256.Create(Vector128.Create(value[0]), Vector128.Create(value[1]));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> DuplicateHigh(Vector256<double> value)
        {
            if (Avx2.IsSupported)
            {
                return Avx2.Permute4x64(value, 0xfa);
            }
            return Vector256.Create(Vector128.Create(value[2]), Vector128.Create(value[3]));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void AnalyzePairs(ReadOnlySpan<double> input, Span<Complex> output, Span<double> history)
        {
            Span<Vector256<double>> samples = MemoryMarshal.Cast<double, Vector256<double>>(history);
            ReadOnlySpan<Vector256<double>> source = MemoryMarshal.Cast<double, Vector256<double>>(input);
            for (int index = 0; index < source.Length; index++)
            {
                samples[source.Length - 1 - index] = AacVector.Reverse(source[index]) * 32768;
            }
            Span<Complex> work = stackalloc Complex[64];
            Span<Vector256<double>> target = MemoryMarshal.Cast<Complex, Vector256<double>>(work);
            ReadOnlySpan<Vector256<double>> taps = MemoryMarshal.Cast<double, Vector256<double>>(HalfRateWindow);
            ReadOnlySpan<Vector256<double>> rotations = MemoryMarshal.Cast<Complex, Vector256<double>>(AnalysisPreRotation);
            ReadOnlySpan<int> reversed = FullRatePlan.Reversed;
            // Four adjacent bands supply two pairs of butterflies in bit-reversed order.
            for (int index = 0; index < 4; index++)
            {
                Vector256<double> a = Filter(samples, taps, index);
                Vector256<double> b = Filter(samples, taps, index + 8);
                Vector256<double> c = Filter(samples, taps, index + 4);
                Vector256<double> d = Filter(samples, taps, index + 12);
                int pair = 2 * index;
                RotateAndStore(target, rotations, reversed, pair,
                    DuplicateLow(a), DuplicateLow(b), DuplicateLow(c), DuplicateLow(d));
                RotateAndStore(target, rotations, reversed, pair + 1,
                    DuplicateHigh(a), DuplicateHigh(b), DuplicateHigh(c), DuplicateHigh(d));
            }
            AacFourier.TransformRemainingStages(work, FullRatePlan.Rotations, default);
            Span<Vector256<double>> result = MemoryMarshal.Cast<Complex, Vector256<double>>(output);
            ReadOnlySpan<Vector256<double>> post = MemoryMarshal.Cast<Complex, Vector256<double>>(AnalysisPostRotation);
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = AacComplex.Multiply(target[index] ^ Conjugation, post[index]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> Filter(ReadOnlySpan<Vector256<double>> samples, ReadOnlySpan<Vector256<double>> taps, int index)
        {
            Vector256<double> sum = samples[index] * taps[index];
            for (int tap = index + 16; tap < 80; tap += 16)
            {
                sum += samples[tap] * taps[tap];
            }
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RotateAndStore(Span<Vector256<double>> target, ReadOnlySpan<Vector256<double>> rotations,
            ReadOnlySpan<int> reversed, int pair, Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d)
        {
            AacFourier.ButterflyPair(a * rotations[pair], b * rotations[pair + 16], c * rotations[pair + 8], d * rotations[pair + 24],
                out a, out b, out c, out d);
            AacFourier.StorePair(target, reversed, 2 * pair, a, b, c, d);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void ModulatePairs(ReadOnlySpan<Complex> input, Span<double> history)
        {
            Span<Complex> work = stackalloc Complex[64];
            work = work[..input.Length];
            ReadOnlySpan<Vector256<double>> bands = MemoryMarshal.Cast<Complex, Vector256<double>>(input);
            ReadOnlySpan<Vector256<double>> pre = MemoryMarshal.Cast<Complex, Vector256<double>>(SynthesisPreRotation);
            Span<Vector256<double>> values = MemoryMarshal.Cast<Complex, Vector256<double>>(work);
            int half = bands.Length / 2;
            ReadOnlySpan<int> reversed = synthesisPlan.Reversed;
            // Mirrored butterflies share the same four adjacent even/odd input pairs.
            for (int pair = 0; pair < half / 2; pair++)
            {
                int mirror = half - 1 - pair;
                Vector256<double> low = AacComplex.Multiply(bands[pair], pre[pair]);
                Vector256<double> high = AacComplex.Multiply(bands[pair + half], pre[pair + half]);
                Vector256<double> lowMirror = AacComplex.Multiply(bands[mirror], pre[mirror]);
                Vector256<double> highMirror = AacComplex.Multiply(bands[mirror + half], pre[mirror + half]);
                Vector256<double> a = AacVector.LowerPair(low, lowMirror) ^ Conjugation;
                Vector256<double> b = AacVector.UpperPair(highMirror, high);
                Vector256<double> c = AacVector.LowerPair(high, highMirror) ^ Conjugation;
                Vector256<double> d = AacVector.UpperPair(lowMirror, low);
                AacFourier.ButterflyPair(a, b, c, d, out a, out b, out c, out d);
                AacFourier.StorePair(values, reversed[pair] / 2, reversed[mirror] / 2, a, b, c, d);
            }
            AacFourier.TransformRemainingStages(work, synthesisPlan.Rotations, default);
            ReadOnlySpan<Vector256<double>> post = MemoryMarshal.Cast<Complex, Vector256<double>>(synthesisPostRotation);
            Span<Vector256<double>> result = MemoryMarshal.Cast<double, Vector256<double>>(history);
            for (int index = 0; index < values.Length; index += 2)
            {
                Vector256<double> first = AacComplex.Multiply(values[index], post[index]);
                Vector256<double> second = AacComplex.Multiply(values[index + 1], post[index + 1]);
                if (Avx2.IsSupported)
                {
                    result[index / 2] = Avx2.Permute4x64(Avx.UnpackLow(first, second), 0xd8) * (1.0 / 32);
                    result[half + index / 2] = Avx2.Permute4x64(Avx.UnpackHigh(first, second), 0xd8) * (1.0 / 32);
                }
                else
                {
                    result[index / 2] = Vector256.Create(first[0], first[2], second[0], second[2]) * (1.0 / 32);
                    result[half + index / 2] = Vector256.Create(first[1], first[3], second[1], second[3]) * (1.0 / 32);
                }
            }
        }
    }
}
