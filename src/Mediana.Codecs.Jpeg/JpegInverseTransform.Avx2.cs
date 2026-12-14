// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Jpeg
{
    internal readonly ref partial struct JpegInverseTransform
    {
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
            Transform(Avx.ConvertToVector256Double(x04.GetLower()).AsVector(), Avx.ConvertToVector256Double(x15.GetLower()).AsVector(),
                Avx.ConvertToVector256Double(x26.GetLower()).AsVector(), Avx.ConvertToVector256Double(x37.GetLower()).AsVector(),
                Avx.ConvertToVector256Double(x04.GetUpper()).AsVector(), Avx.ConvertToVector256Double(x15.GetUpper()).AsVector(),
                Avx.ConvertToVector256Double(x26.GetUpper()).AsVector(), Avx.ConvertToVector256Double(x37.GetUpper()).AsVector(),
                out Vector<double> r0, out Vector<double> r1, out Vector<double> r2, out Vector<double> r3,
                out Vector<double> r4, out Vector<double> r5, out Vector<double> r6, out Vector<double> r7);
            Transpose(r0.AsVector256(), r1.AsVector256(), r2.AsVector256(), r3.AsVector256(), intermediate);
            Transpose(r4.AsVector256(), r5.AsVector256(), r6.AsVector256(), r7.AsVector256(), intermediate[4..]);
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
            Transform(rows[0].AsVector(), rows[1].AsVector(), rows[2].AsVector(), rows[3].AsVector(),
                rows[8].AsVector(), rows[9].AsVector(), rows[10].AsVector(), rows[11].AsVector(),
                out Vector<double> r0, out Vector<double> r1, out Vector<double> r2, out Vector<double> r3,
                out Vector<double> r4, out Vector<double> r5, out Vector<double> r6, out Vector<double> r7);
            Vector128<int> edge = Vector128<int>.Zero;
            Store(r0.AsVector256(), output, ref edge);
            Store(r1.AsVector256(), output[stride..], ref edge);
            Store(r2.AsVector256(), output[(2 * stride)..], ref edge);
            Store(r3.AsVector256(), output[(3 * stride)..], ref edge);
            Store(r4.AsVector256(), output[(4 * stride)..], ref edge);
            Store(r5.AsVector256(), output[(5 * stride)..], ref edge);
            Store(r6.AsVector256(), output[(6 * stride)..], ref edge);
            Store(r7.AsVector256(), output[(7 * stride)..], ref edge);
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
    }
}
