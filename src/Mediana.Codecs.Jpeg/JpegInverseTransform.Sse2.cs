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
        private void WritePairs(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            Span<Vector<double>> rows = MemoryMarshal.Cast<double, Vector<double>>(workspace);
            for (int i = 0; i < 64; i += 16)
            {
                Span<Vector<double>> pair = rows.Slice(i / 2, 8);
                ReadOnlySpan<int> values = coefficients.Slice(i, 16);
                if (!values.ContainsAnyExcept(0))
                {
                    pair.Clear();
                    continue;
                }
                HorizontalPair(values, quantization.Slice(i, 16), pair);
            }
            Vector128<int> boundary = Vector128<int>.Zero;
            for (int i = 0; i < 4; i++)
            {
                boundary |= VerticalPair(rows[i..], output[(i * 2)..], stride);
            }
            if (!Vector128.EqualsAll(boundary, Vector128<int>.Zero))
            {
                WriteVector(coefficients, quantization, output, stride);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void HorizontalPair(ReadOnlySpan<int> values, ReadOnlySpan<int> scales, Span<Vector<double>> pair)
        {
            ref int input = ref MemoryMarshal.GetReference(values[..16]);
            ref int scale = ref MemoryMarshal.GetReference(scales[..16]);
            Vector128<int> a = Vector128.LoadUnsafe(ref input) * Vector128.LoadUnsafe(ref scale);
            Vector128<int> b = Vector128.LoadUnsafe(ref input, 8) * Vector128.LoadUnsafe(ref scale, 8);
            Vector128<int> c = Vector128.LoadUnsafe(ref input, 4) * Vector128.LoadUnsafe(ref scale, 4);
            Vector128<int> d = Vector128.LoadUnsafe(ref input, 12) * Vector128.LoadUnsafe(ref scale, 12);
            Unpack(a, b, out Vector<double> x0, out Vector<double> x1, out Vector<double> x2, out Vector<double> x3);
            Unpack(c, d, out Vector<double> x4, out Vector<double> x5, out Vector<double> x6, out Vector<double> x7);
            Transform(x0, x1, x2, x3, x4, x5, x6, x7, out Vector<double> r0, out Vector<double> r1,
                out Vector<double> r2, out Vector<double> r3, out Vector<double> r4, out Vector<double> r5,
                out Vector<double> r6, out Vector<double> r7);
            pair[0] = Sse2.UnpackLow(r0.AsVector128(), r1.AsVector128()).AsVector();
            pair[1] = Sse2.UnpackLow(r2.AsVector128(), r3.AsVector128()).AsVector();
            pair[2] = Sse2.UnpackLow(r4.AsVector128(), r5.AsVector128()).AsVector();
            pair[3] = Sse2.UnpackLow(r6.AsVector128(), r7.AsVector128()).AsVector();
            pair[4] = Sse2.UnpackHigh(r0.AsVector128(), r1.AsVector128()).AsVector();
            pair[5] = Sse2.UnpackHigh(r2.AsVector128(), r3.AsVector128()).AsVector();
            pair[6] = Sse2.UnpackHigh(r4.AsVector128(), r5.AsVector128()).AsVector();
            pair[7] = Sse2.UnpackHigh(r6.AsVector128(), r7.AsVector128()).AsVector();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Unpack(Vector128<int> a, Vector128<int> b, out Vector<double> x0, out Vector<double> x1,
            out Vector<double> x2, out Vector<double> x3)
        {
            Vector128<int> lo = Sse2.UnpackLow(a, b);
            Vector128<int> hi = Sse2.UnpackHigh(a, b);
            x0 = Sse2.ConvertToVector128Double(lo).AsVector();
            x1 = Sse2.ConvertToVector128Double(Sse2.ShiftRightLogical128BitLane(lo, 8)).AsVector();
            x2 = Sse2.ConvertToVector128Double(hi).AsVector();
            x3 = Sse2.ConvertToVector128Double(Sse2.ShiftRightLogical128BitLane(hi, 8)).AsVector();
        }

        private static Vector128<int> VerticalPair(ReadOnlySpan<Vector<double>> rows, Span<byte> output, int stride)
        {
            Transform(rows[0], rows[4], rows[8], rows[12], rows[16], rows[20], rows[24], rows[28],
                out Vector<double> r0, out Vector<double> r1, out Vector<double> r2, out Vector<double> r3,
                out Vector<double> r4, out Vector<double> r5, out Vector<double> r6, out Vector<double> r7);
            Vector128<int> edge = Vector128<int>.Zero;
            StoreTwoRows(r0, r1, output, stride, ref edge);
            StoreTwoRows(r2, r3, output[(2 * stride)..], stride, ref edge);
            StoreTwoRows(r4, r5, output[(4 * stride)..], stride, ref edge);
            StoreTwoRows(r6, r7, output[(6 * stride)..], stride, ref edge);
            return edge;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreTwoRows(Vector<double> upper, Vector<double> lower, Span<byte> output, int stride,
            ref Vector128<int> boundary)
        {
            Vector128<int> a = ToIntegers(upper, ref boundary);
            Vector128<int> b = ToIntegers(lower, ref boundary);
            Vector128<int> four = Sse2.UnpackLow(a.AsInt64(), b.AsInt64()).AsInt32();
            Vector128<short> pixels = Sse2.PackSignedSaturate(four, four);
            uint packed = Sse2.PackUnsignedSaturate(pixels, pixels).AsUInt32().ToScalar();
            ushort top = (ushort)packed;
            ushort bottom = (ushort)(packed >> 16);
            MemoryMarshal.Write(output, in top);
            MemoryMarshal.Write(output[stride..], in bottom);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> ToIntegers(Vector<double> values, ref Vector128<int> boundary)
        {
            Vector128<double> v = values.AsVector128();
            Vector128<int> min = Sse2.ConvertToVector128Int32WithTruncation(v + Vector128.Create(128.5 - RoundingGuard));
            boundary |= min ^ Sse2.ConvertToVector128Int32WithTruncation(v + Vector128.Create(128.5 + RoundingGuard));
            return min;
        }
    }
}
