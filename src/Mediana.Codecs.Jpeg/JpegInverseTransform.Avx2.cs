// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

        private static void WriteRepeatedRow(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            ReadOnlySpan<Vector512<double>> basis = MemoryMarshal.Cast<double, Vector512<double>>(BasisByFrequency);
            Vector512<double> sum = Vector512<double>.Zero;
            for (int u = 0; u < 8; u++)
            {
                sum += basis[u] * (coefficients[u] * (double)quantization[u]);
            }
            Vector512<double> values = sum * C0 + Vector512.Create(128.5);
            Vector128<int> low = Avx.ConvertToVector128Int32WithTruncation(values.GetLower());
            Vector128<int> high = Avx.ConvertToVector128Int32WithTruncation(values.GetUpper());
            Vector128<short> pixels = Sse2.PackSignedSaturate(low, high);
            FillRows(Sse2.PackUnsignedSaturate(pixels, pixels).AsUInt64().ToScalar(), output, stride);
        }

        private void WriteWide(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            Span<Vector256<double>> intermediate = MemoryMarshal.Cast<double, Vector256<double>>(workspace);
            Horizontal(coefficients, quantization, intermediate);
            if (coefficients[32..64].ContainsAnyExcept(0))
            {
                Horizontal(coefficients[32..], quantization[32..], intermediate[8..]);
            }
            else { intermediate[8..].Clear(); }
            Vector128<int> boundary = Vertical(intermediate, output, stride);
            boundary |= Vertical(intermediate[4..], output[4..], stride);
            if (!Vector128.EqualsAll(boundary, Vector128<int>.Zero))
            {
                WriteVector(coefficients, quantization, output, stride);
            }
        }

        private static void Horizontal(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<Vector256<double>> intermediate)
        {
            ref int input = ref MemoryMarshal.GetReference(coefficients[..32]);
            ref int scale = ref MemoryMarshal.GetReference(quantization[..32]);
            Vector256<int> a = Vector256.LoadUnsafe(ref input) * Vector256.LoadUnsafe(ref scale);
            Vector256<int> b = Vector256.LoadUnsafe(ref input, 8) * Vector256.LoadUnsafe(ref scale, 8);
            Vector256<int> c = Vector256.LoadUnsafe(ref input, 16) * Vector256.LoadUnsafe(ref scale, 16);
            Vector256<int> d = Vector256.LoadUnsafe(ref input, 24) * Vector256.LoadUnsafe(ref scale, 24);
            // Transpose four coefficient rows in each 128-bit lane before widening.
            // Each double vector then evaluates one frequency for four rows in parallel.
            Vector256<int> ab0 = Avx2.UnpackLow(a, b);
            Vector256<int> ab1 = Avx2.UnpackHigh(a, b);
            Vector256<int> cd0 = Avx2.UnpackLow(c, d);
            Vector256<int> cd1 = Avx2.UnpackHigh(c, d);
            Vector256<int> x04 = Avx2.UnpackLow(ab0.AsInt64(), cd0.AsInt64()).AsInt32();
            Vector256<int> x15 = Avx2.UnpackHigh(ab0.AsInt64(), cd0.AsInt64()).AsInt32();
            Vector256<int> x26 = Avx2.UnpackLow(ab1.AsInt64(), cd1.AsInt64()).AsInt32();
            Vector256<int> x37 = Avx2.UnpackHigh(ab1.AsInt64(), cd1.AsInt64()).AsInt32();
            Transform(Avx.ConvertToVector256Double(x04.GetLower()), Avx.ConvertToVector256Double(x15.GetLower()),
                Avx.ConvertToVector256Double(x26.GetLower()), Avx.ConvertToVector256Double(x37.GetLower()),
                Avx.ConvertToVector256Double(x04.GetUpper()), Avx.ConvertToVector256Double(x15.GetUpper()),
                Avx.ConvertToVector256Double(x26.GetUpper()), Avx.ConvertToVector256Double(x37.GetUpper()),
                out Vector256<double> r0, out Vector256<double> r1, out Vector256<double> r2, out Vector256<double> r3,
                out Vector256<double> r4, out Vector256<double> r5, out Vector256<double> r6, out Vector256<double> r7);
            Transpose(r0, r1, r2, r3, intermediate);
            Transpose(r4, r5, r6, r7, intermediate[4..]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transpose(Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d,
            Span<Vector256<double>> target)
        {
            Vector256<double> ab0 = Avx.UnpackLow(a, b);
            Vector256<double> ab1 = Avx.UnpackHigh(a, b);
            Vector256<double> cd0 = Avx.UnpackLow(c, d);
            Vector256<double> cd1 = Avx.UnpackHigh(c, d);
            target[0] = Avx.Permute2x128(ab0, cd0, 0x20);
            target[1] = Avx.Permute2x128(ab1, cd1, 0x20);
            target[2] = Avx.Permute2x128(ab0, cd0, 0x31);
            target[3] = Avx.Permute2x128(ab1, cd1, 0x31);
        }

        private static Vector128<int> Vertical(ReadOnlySpan<Vector256<double>> rows, Span<byte> output, int stride)
        {
            Transform(rows[0], rows[1], rows[2], rows[3], rows[8], rows[9], rows[10], rows[11],
                out Vector256<double> r0, out Vector256<double> r1, out Vector256<double> r2, out Vector256<double> r3,
                out Vector256<double> r4, out Vector256<double> r5, out Vector256<double> r6, out Vector256<double> r7);
            Vector128<int> edge = Vector128<int>.Zero;
            Store(r0, output, ref edge);
            Store(r1, output[stride..], ref edge);
            Store(r2, output[(2 * stride)..], ref edge);
            Store(r3, output[(3 * stride)..], ref edge);
            Store(r4, output[(4 * stride)..], ref edge);
            Store(r5, output[(5 * stride)..], ref edge);
            Store(r6, output[(6 * stride)..], ref edge);
            Store(r7, output[(7 * stride)..], ref edge);
            return edge;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store(Vector256<double> values, Span<byte> output, ref Vector128<int> boundary)
        {
            Vector128<int> min = Avx.ConvertToVector128Int32WithTruncation(values + Vector256.Create(128.5 - RoundingGuard));
            boundary |= min ^ Avx.ConvertToVector128Int32WithTruncation(values + Vector256.Create(128.5 + RoundingGuard));
            Vector128<short> pixels = Sse2.PackSignedSaturate(min, min);
            uint packed = Sse2.PackUnsignedSaturate(pixels, pixels).AsUInt32().ToScalar();
            MemoryMarshal.Write(output, in packed);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Transform(Vector256<double> x0, Vector256<double> x1, Vector256<double> x2, Vector256<double> x3,
            Vector256<double> x4, Vector256<double> x5, Vector256<double> x6, Vector256<double> x7,
            out Vector256<double> r0, out Vector256<double> r1, out Vector256<double> r2, out Vector256<double> r3,
            out Vector256<double> r4, out Vector256<double> r5, out Vector256<double> r6, out Vector256<double> r7)
        {
            Vector256<double> sum = (x0 + x4) * C0;
            Vector256<double> difference = (x0 - x4) * C0;
            Vector256<double> even0 = Vector256.MultiplyAddEstimate(x2, Vector256.Create(C2), x6 * C6);
            Vector256<double> even1 = Vector256.MultiplyAddEstimate(x2, Vector256.Create(C6), x6 * -C2);
            Vector256<double> odd0 = Dot(x1, x3, x5, x7, C1, C3, C5, C7);
            Vector256<double> odd1 = Dot(x1, x3, x5, x7, C3, -C7, -C1, -C5);
            Vector256<double> odd2 = Dot(x1, x3, x5, x7, C5, -C1, C7, C3);
            Vector256<double> odd3 = Dot(x1, x3, x5, x7, C7, -C5, C3, -C1);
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
        private static Vector256<double> Dot(Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d,
            double wa, double wb, double wc, double wd)
        {
            Vector256<double> value = Vector256.MultiplyAddEstimate(a, Vector256.Create(wa), b * wb);
            value = Vector256.MultiplyAddEstimate(c, Vector256.Create(wc), value);
            return Vector256.MultiplyAddEstimate(d, Vector256.Create(wd), value);
        }
    }
}
