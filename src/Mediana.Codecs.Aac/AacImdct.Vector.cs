// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Aac
{
    internal static partial class AacImdct
    {
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void PreRotatePairs(ReadOnlySpan<double> spectrum, Span<Complex> work, AacImdctPlan plan)
        {
            ref double input = ref MemoryMarshal.GetReference(spectrum);
            ref double factors = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(plan.PreRotation.AsSpan()));
            Span<Vector256<double>> target = MemoryMarshal.Cast<Complex, Vector256<double>>(work);
            ReadOnlySpan<int> reversed = plan.Reversed;
            nuint stride = (nuint)work.Length / 2;
            // Fold the first radix-4 stage into the permutation. The high two index bits
            // become the low two bits of each destination butterfly.
            for (int i = 0; i < work.Length / 4; i += 2)
            {
                nuint index = (nuint)(i * 2);
                Vector256<double> a = RotateInput(ref input, ref factors, stride * 4, index);
                Vector256<double> b = RotateInput(ref input, ref factors, stride * 4, index + stride * 2);
                Vector256<double> c = RotateInput(ref input, ref factors, stride * 4, index + stride);
                Vector256<double> d = RotateInput(ref input, ref factors, stride * 4, index + stride * 3);
                AacFourier.ButterflyPair(a, b, c, d, out a, out b, out c, out d);
                AacFourier.StorePair(target, reversed, i, a, b, c, d);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> RotateInput(ref double input, ref double factors, nuint size, nuint index)
        {
            Vector256<double> first = Vector256.LoadUnsafe(ref input, index);
            Vector256<double> last = Vector256.LoadUnsafe(ref input, size - index - 4);
            Vector256<double> pairs = Avx.IsSupported
                ? Avx.Shuffle(first, Avx.Permute2x128(last, last, 1), 0b1010)
                : Vector256.Create(first[0], last[3], first[2], last[1]);
            return AacComplex.Multiply(pairs, Vector256.LoadUnsafe(ref factors, index));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void PostRotatePairs(ReadOnlySpan<Complex> work, Span<double> output, ReadOnlySpan<Complex> post)
        {
            ref double source = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(work));
            ref double factors = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(post));
            ref double target = ref MemoryMarshal.GetReference(output);
            nuint quarter = (nuint)work.Length;
            for (nuint i = 0; i < quarter; i += 4)
            {
                RotatePair(ref source, ref factors, quarter, i, out Vector256<double> left, out Vector256<double> right);
                left.StoreUnsafe(ref target, quarter + i);
                right.StoreUnsafe(ref target, 3 * quarter + i);
                AacVector.Reverse(-left).StoreUnsafe(ref target, quarter - i - 4);
                AacVector.Reverse(right).StoreUnsafe(ref target, 3 * quarter - i - 4);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RotatePair(ref double source, ref double factors, nuint quarter, nuint i,
            out Vector256<double> left, out Vector256<double> right)
        {
            nuint opposite = 2 * quarter - i - 4;
            Vector256<double> a = AacComplex.Multiply(Vector256.LoadUnsafe(ref source, i), Vector256.LoadUnsafe(ref factors, i));
            Vector256<double> b = AacComplex.Multiply(Vector256.LoadUnsafe(ref source, opposite), Vector256.LoadUnsafe(ref factors, opposite));
            if (!Avx.IsSupported)
            {
                left = Vector256.Create(a[1], b[2], a[3], b[0]) ^ Vector256.Create(0.0, -0.0, 0.0, -0.0);
                right = Vector256.Create(a[0], b[3], a[2], b[1]) ^ Vector256.Create(-0.0, 0.0, -0.0, 0.0);
                return;
            }
            b = Avx.Permute2x128(b, b, 1);

            // Paired FFT bins produce two mirrored sample groups around N/2 and 3N/2.
            left = Avx.Shuffle(a, b, 0b0101) ^ Vector256.Create(0.0, -0.0, 0.0, -0.0);
            right = Avx.Shuffle(a, b, 0b1010) ^ Vector256.Create(-0.0, 0.0, -0.0, 0.0);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public static void SynthesizeLongPairs(ReadOnlySpan<double> spectrum, Span<Complex> work, Span<double> overlap,
            Span<double> output, int previousShape, int shape, CancellationToken cancellationToken)
        {
            const nuint half = 512;
            if (spectrum.Length != 1024 || overlap.Length != 1024 || output.Length != 1024 || work.Length < 512)
            {
                throw new ArgumentException("AAC long synthesis requires a complete channel and Fourier workspace.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            work = work[..512];
            PreRotatePairs(spectrum, work, Long);
            AacFourier.TransformRemainingStages(work, Long.Rotations, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ref double source = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(work));
            ref double factors = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<Complex, double>(Long.PostRotation.AsSpan()));
            ref double previous = ref MemoryMarshal.GetReference(AacWindows.Get(1024, previousShape));
            ref double current = ref MemoryMarshal.GetReference(AacWindows.Get(1024, shape));
            ref double history = ref MemoryMarshal.GetReference(overlap);
            ref double samples = ref MemoryMarshal.GetReference(output);
            for (nuint i = 0; i < half; i += 4)
            {
                RotatePair(ref source, ref factors, half, i, out Vector256<double> left, out Vector256<double> right);
                nuint lower = half - i - 4;
                nuint upper = half + i;
                Vector256<double> low = AacVector.Reverse(-left) * Vector256.LoadUnsafe(ref previous, lower);
                Vector256<double> high = left * Vector256.LoadUnsafe(ref previous, upper);
                ((Vector256.LoadUnsafe(ref history, lower) + low) * (1.0 / 32768)).StoreUnsafe(ref samples, lower);
                ((Vector256.LoadUnsafe(ref history, upper) + high) * (1.0 / 32768)).StoreUnsafe(ref samples, upper);
                AacVector.Reverse(right * Vector256.LoadUnsafe(ref current, upper)).StoreUnsafe(ref history, lower);
                (right * AacVector.Reverse(Vector256.LoadUnsafe(ref current, lower))).StoreUnsafe(ref history, upper);
            }
        }
    }
}
