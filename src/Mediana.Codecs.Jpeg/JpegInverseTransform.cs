// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegInverseTransform
    {
        // Mirrored rows share even terms and negate odd terms. Resolve rounding boundaries
        // in the original summation order. The guard covers both dot products, including
        // cosine asymmetry, at the maximum dequantized magnitude (2048 * 65535).
        private const double RoundingGuard = 1.0 / 16384;
        private static readonly double[] BasisByFrequency = TransposeBasis();

        internal static void Write(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            if (!coefficients[1..64].ContainsAnyExcept(0))
            {
                JpegReducedTransform.WriteConstant(coefficients[0] * quantization[0], output, stride, 8);
                return;
            }
            if (Avx2.IsSupported)
            {
                WriteWide(coefficients, quantization, output, stride);
                return;
            }
            if (Vector.IsHardwareAccelerated)
            {
                WriteVector(coefficients, quantization, output, stride);
                return;
            }
            WriteScalar(coefficients, quantization, output, stride);
        }

        private static void WriteWide(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            Span<Vector512<double>> intermediate = stackalloc Vector512<double>[8];
            ReadOnlySpan<Vector512<double>> basis = MemoryMarshal.Cast<double, Vector512<double>>(BasisByFrequency);
            for (int row = 0; row < 8; row++)
            {
                int index = row * 8;
                Vector256<int> values = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(coefficients), (nuint)index);
                if (Vector256.EqualsAll(values, Vector256<int>.Zero))
                {
                    intermediate[row] = Vector512<double>.Zero;
                    continue;
                }
                Vector256<int> scale = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(quantization[..64]), (nuint)index);
                Vector256<int> scaled = values * scale;
                Vector256<double> low = Avx.ConvertToVector256Double(scaled.GetLower());
                Vector256<double> even = basis[0].GetLower() * low[0];
                Vector256<double> odd = basis[1].GetLower() * low[1];
                even = Vector256.MultiplyAddEstimate(basis[2].GetLower(), Vector256.Create(low[2]), even);
                odd = Vector256.MultiplyAddEstimate(basis[3].GetLower(), Vector256.Create(low[3]), odd);
                if (!Vector128.EqualsAll(scaled.GetUpper(), Vector128<int>.Zero))
                {
                    Vector256<double> high = Avx.ConvertToVector256Double(scaled.GetUpper());
                    even = Vector256.MultiplyAddEstimate(basis[4].GetLower(), Vector256.Create(high[0]), even);
                    odd = Vector256.MultiplyAddEstimate(basis[5].GetLower(), Vector256.Create(high[1]), odd);
                    even = Vector256.MultiplyAddEstimate(basis[6].GetLower(), Vector256.Create(high[2]), even);
                    odd = Vector256.MultiplyAddEstimate(basis[7].GetLower(), Vector256.Create(high[3]), odd);
                }
                intermediate[row] = Vector512.Create(even + odd, Avx2.Permute4x64(even - odd, 0x1b));
            }
            ReadOnlySpan<double> weights = JpegTransform.Basis;
            Vector128<int> boundary = Vector128<int>.Zero;
            for (int y = 0; y < 4; y++)
            {
                int at = y * 8;
                Vector512<double> even = intermediate[0] * weights[at];
                Vector512<double> odd = intermediate[1] * weights[at + 1];
                even = Vector512.MultiplyAddEstimate(intermediate[2], Vector512.Create(weights[at + 2]), even);
                odd = Vector512.MultiplyAddEstimate(intermediate[3], Vector512.Create(weights[at + 3]), odd);
                even = Vector512.MultiplyAddEstimate(intermediate[4], Vector512.Create(weights[at + 4]), even);
                odd = Vector512.MultiplyAddEstimate(intermediate[5], Vector512.Create(weights[at + 5]), odd);
                even = Vector512.MultiplyAddEstimate(intermediate[6], Vector512.Create(weights[at + 6]), even);
                odd = Vector512.MultiplyAddEstimate(intermediate[7], Vector512.Create(weights[at + 7]), odd);
                even += Vector512.Create(128.5);
                Store(even + odd, output.Slice(y * stride, 8), ref boundary);
                Store(even - odd, output.Slice((7 - y) * stride, 8), ref boundary);
            }
            if (!Vector128.EqualsAll(boundary, Vector128<int>.Zero))
            {
                WriteScalar(coefficients, quantization, output, stride);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store(Vector512<double> values, Span<byte> output, ref Vector128<int> boundary)
        {
            Vector512<double> min = values - Vector512.Create(RoundingGuard);
            Vector512<double> max = values + Vector512.Create(RoundingGuard);
            Vector128<int> lo = Avx.ConvertToVector128Int32WithTruncation(min.GetLower());
            Vector128<int> hi = Avx.ConvertToVector128Int32WithTruncation(min.GetUpper());
            boundary |= lo ^ Avx.ConvertToVector128Int32WithTruncation(max.GetLower());
            boundary |= hi ^ Avx.ConvertToVector128Int32WithTruncation(max.GetUpper());
            Vector128<short> pixels = Sse2.PackSignedSaturate(lo, hi);
            Sse2.PackUnsignedSaturate(pixels, pixels).GetLower().CopyTo(output);
        }

        private static void WriteVector(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            int vectorsPerRow = 8 / Vector<double>.Count;
            Span<Vector<double>> intermediate = stackalloc Vector<double>[8 * vectorsPerRow];
            ReadOnlySpan<Vector<double>> basis = MemoryMarshal.Cast<double, Vector<double>>(BasisByFrequency);
            int activeRows = 0;
            for (int v = 0; v < 8; v++)
            {
                Span<Vector<double>> row = intermediate.Slice(v * vectorsPerRow, vectorsPerRow);
                row.Clear();
                for (int u = 0; u < 8; u++)
                {
                    int index = v * 8 + u;
                    int coefficient = coefficients[index];
                    if (coefficient == 0)
                    {
                        continue;
                    }
                    activeRows = v + 1;
                    Vector<double> dequantized = new(coefficient * (double)quantization[index]);
                    ReadOnlySpan<Vector<double>> weights = basis.Slice(u * vectorsPerRow, vectorsPerRow);
                    for (int indexInRow = 0; indexInRow < row.Length; indexInRow++)
                    {
                        row[indexInRow] += dequantized * weights[indexInRow];
                    }
                }
            }
            Span<Vector<double>> sums = stackalloc Vector<double>[vectorsPerRow];
            ReadOnlySpan<double> values = MemoryMarshal.Cast<Vector<double>, double>(sums);
            for (int y = 0; y < 8; y++)
            {
                sums.Clear();
                for (int v = 0; v < activeRows; v++)
                {
                    Vector<double> weight = new(JpegTransform.Basis[y * 8 + v]);
                    ReadOnlySpan<Vector<double>> row = intermediate.Slice(v * vectorsPerRow, vectorsPerRow);
                    for (int indexInRow = 0; indexInRow < sums.Length; indexInRow++)
                    {
                        sums[indexInRow] += row[indexInRow] * weight;
                    }
                }
                Span<byte> pixels = output.Slice(y * stride, 8);
                for (int x = 0; x < pixels.Length; x++)
                {
                    pixels[x] = ToSample(values[x]);
                }
            }
        }

        private static void WriteScalar(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            Span<double> intermediate = stackalloc double[64];
            for (int v = 0; v < 8; v++)
            {
                for (int x = 0; x < 8; x++)
                {
                    double sum = 0;
                    for (int u = 0; u < 8; u++)
                    {
                        int index = v * 8 + u;
                        sum += coefficients[index] * (double)quantization[index] * JpegTransform.Basis[x * 8 + u];
                    }
                    intermediate[v * 8 + x] = sum;
                }
            }
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    double sum = 0;
                    for (int v = 0; v < 8; v++)
                    {
                        sum += intermediate[v * 8 + x] * JpegTransform.Basis[y * 8 + v];
                    }
                    output[y * stride + x] = Clamp((int)Math.Floor(sum + 128.5));
                }
            }
        }

        private static byte ToSample(double value) => (byte)Math.Clamp(value + 128.5, 0, 255);

        private static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);

        private static double[] TransposeBasis()
        {
            ReadOnlySpan<double> basis = JpegTransform.Basis;
            double[] transposed = new double[64];
            for (int frequency = 0; frequency < 8; frequency++)
            {
                for (int position = 0; position < 8; position++)
                {
                    transposed[frequency * 8 + position] = basis[position * 8 + frequency];
                }
            }
            return transposed;
        }
    }
}
