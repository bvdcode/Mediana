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
            return DuplicateComponents(value.GetLower());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> DuplicateHigh(Vector256<double> value)
        {
            if (Avx2.IsSupported)
            {
                return Avx2.Permute4x64(value, 0xfa);
            }
            return DuplicateComponents(value.GetUpper());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> DuplicateComponents(Vector128<double> value)
        {
            return Vector256.Create(Vector128.Shuffle(value, Vector128.Create(0L)), Vector128.Shuffle(value, Vector128.Create(1L)));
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
            Span<Complex> work = stackalloc Complex[32];
            Span<Vector256<double>> target = MemoryMarshal.Cast<Complex, Vector256<double>>(work);
            ReadOnlySpan<Vector256<double>> taps = MemoryMarshal.Cast<double, Vector256<double>>(HalfRateWindow);
            ReadOnlySpan<Vector256<double>> rotations = MemoryMarshal.Cast<Complex, Vector256<double>>(AnalysisPreRotation);
            ReadOnlySpan<int> reversed = HalfRatePlan.Reversed;
            for (int index = 0; index < 2; index++)
            {
                FilterAndFold(samples, taps, rotations, index, out Vector256<double> a, out Vector256<double> a1);
                FilterAndFold(samples, taps, rotations, index + 4, out Vector256<double> b, out Vector256<double> b1);
                FilterAndFold(samples, taps, rotations, index + 2, out Vector256<double> c, out Vector256<double> c1);
                FilterAndFold(samples, taps, rotations, index + 6, out Vector256<double> d, out Vector256<double> d1);
                AacFourier.ButterflyPair(a, b, c, d, out a, out b, out c, out d);
                AacFourier.StorePair(target, reversed, 4 * index, a, b, c, d);
                AacFourier.ButterflyPair(a1, b1, c1, d1, out a1, out b1, out c1, out d1);
                AacFourier.StorePair(target, reversed, 4 * index + 2, a1, b1, c1, d1);
            }
            AacFourier.TransformRemainingStages(work, HalfRatePlan.Rotations, default);
            Span<Vector256<double>> result = MemoryMarshal.Cast<Complex, Vector256<double>>(output);
            ReadOnlySpan<Vector256<double>> post = MemoryMarshal.Cast<Complex, Vector256<double>>(AnalysisPostRotation);
            for (int index = 0; index < result.Length / 2; index++)
            {
                Vector256<double> first = target[index] ^ Conjugation;
                Vector256<double> second = target[target.Length - 1 - index];
                result[2 * index] = AacComplex.Multiply(Vector256.Create(first.GetLower(), second.GetUpper()), post[2 * index]);
                result[2 * index + 1] = AacComplex.Multiply(Vector256.Create(first.GetUpper(), second.GetLower()), post[2 * index + 1]);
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
        private static void FilterAndFold(ReadOnlySpan<Vector256<double>> samples, ReadOnlySpan<Vector256<double>> taps,
            ReadOnlySpan<Vector256<double>> rotations, int index, out Vector256<double> low, out Vector256<double> high)
        {
            Vector256<double> a = Filter(samples, taps, index);
            Vector256<double> b = Filter(samples, taps, index + 8);
            int pair = 2 * index;
            low = DuplicateLow(a) * rotations[pair] + DuplicateLow(b) * rotations[pair + 16];
            high = DuplicateHigh(a) * rotations[pair + 1] + DuplicateHigh(b) * rotations[pair + 17];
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
                SplitComponents(first, second, out Vector256<double> real, out Vector256<double> imaginary);
                result[index / 2] = real * (1.0 / 32);
                result[half + index / 2] = imaginary * (1.0 / 32);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SplitComponents(Vector256<double> first, Vector256<double> second,
            out Vector256<double> real, out Vector256<double> imaginary)
        {
            if (Avx2.IsSupported)
            {
                real = Avx2.Permute4x64(Avx.UnpackLow(first, second), 0xd8);
                imaginary = Avx2.Permute4x64(Avx.UnpackHigh(first, second), 0xd8);
            }
            else if (Sse2.IsSupported)
            {
                real = Vector256.Create(Sse2.UnpackLow(first.GetLower(), first.GetUpper()),
                    Sse2.UnpackLow(second.GetLower(), second.GetUpper()));
                imaginary = Vector256.Create(Sse2.UnpackHigh(first.GetLower(), first.GetUpper()),
                    Sse2.UnpackHigh(second.GetLower(), second.GetUpper()));
            }
            else
            {
                real = Vector256.Create(first[0], first[2], second[0], second[2]);
                imaginary = Vector256.Create(first[1], first[3], second[1], second[3]);
            }
        }
    }
}
