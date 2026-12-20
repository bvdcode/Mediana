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

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void AnalyzeAvx(ReadOnlySpan<double> input, Span<Complex> output, Span<double> history)
        {
            Span<Vector256<double>> samples = MemoryMarshal.Cast<double, Vector256<double>>(history);
            ReadOnlySpan<Vector256<double>> source = MemoryMarshal.Cast<double, Vector256<double>>(input);
            for (int index = 0; index < source.Length; index++)
            {
                samples[source.Length - 1 - index] = Avx2.Permute4x64(source[index], 0b00011011) * 32768;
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
                    Avx2.Permute4x64(a, 0x50), Avx2.Permute4x64(b, 0x50), Avx2.Permute4x64(c, 0x50), Avx2.Permute4x64(d, 0x50));
                RotateAndStore(target, rotations, reversed, pair + 1,
                    Avx2.Permute4x64(a, 0xfa), Avx2.Permute4x64(b, 0xfa), Avx2.Permute4x64(c, 0xfa), Avx2.Permute4x64(d, 0xfa));
            }
            AacFourier.TransformRemainingStages(work, FullRatePlan.Rotations, default);
            Span<Vector256<double>> result = MemoryMarshal.Cast<Complex, Vector256<double>>(output);
            ReadOnlySpan<Vector256<double>> post = MemoryMarshal.Cast<Complex, Vector256<double>>(AnalysisPostRotation);
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = AacFourier.RotateAvx(target[index] ^ Conjugation, post[index]);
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
            AacFourier.ButterflyAvx(a * rotations[pair], b * rotations[pair + 16], c * rotations[pair + 8], d * rotations[pair + 24],
                out a, out b, out c, out d);
            AacFourier.StorePairAvx(target, reversed, 2 * pair, a, b, c, d);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void ModulateAvx(ReadOnlySpan<Complex> input, Span<double> history)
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
                Vector256<double> low = AacFourier.RotateAvx(bands[pair], pre[pair]);
                Vector256<double> high = AacFourier.RotateAvx(bands[pair + half], pre[pair + half]);
                Vector256<double> lowMirror = AacFourier.RotateAvx(bands[mirror], pre[mirror]);
                Vector256<double> highMirror = AacFourier.RotateAvx(bands[mirror + half], pre[mirror + half]);
                Vector256<double> a = Avx.Permute2x128(low, lowMirror, 0x20) ^ Conjugation;
                Vector256<double> b = Avx.Permute2x128(highMirror, high, 0x31);
                Vector256<double> c = Avx.Permute2x128(high, highMirror, 0x20) ^ Conjugation;
                Vector256<double> d = Avx.Permute2x128(lowMirror, low, 0x31);
                AacFourier.ButterflyAvx(a, b, c, d, out a, out b, out c, out d);
                AacFourier.StorePairAvx(values, reversed[pair] / 2, reversed[mirror] / 2, a, b, c, d);
            }
            AacFourier.TransformRemainingStages(work, synthesisPlan.Rotations, default);
            ReadOnlySpan<Vector256<double>> post = MemoryMarshal.Cast<Complex, Vector256<double>>(synthesisPostRotation);
            Span<Vector256<double>> result = MemoryMarshal.Cast<double, Vector256<double>>(history);
            for (int index = 0; index < values.Length; index += 2)
            {
                Vector256<double> first = AacFourier.RotateAvx(values[index], post[index]);
                Vector256<double> second = AacFourier.RotateAvx(values[index + 1], post[index + 1]);
                result[index / 2] = Avx2.Permute4x64(Avx.UnpackLow(first, second), 0xd8) * (1.0 / 32);
                result[half + index / 2] = Avx2.Permute4x64(Avx.UnpackHigh(first, second), 0xd8) * (1.0 / 32);
            }
        }
    }
}
