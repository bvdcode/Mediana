// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegInverseTransform
    {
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
                Vector512<double> sum = basis[0] * low[0];
                sum += basis[1] * low[1];
                sum += basis[2] * low[2];
                sum += basis[3] * low[3];
                if (!Vector128.EqualsAll(scaled.GetUpper(), Vector128<int>.Zero))
                {
                    Vector256<double> high = Avx.ConvertToVector256Double(scaled.GetUpper());
                    sum += basis[4] * high[0];
                    sum += basis[5] * high[1];
                    sum += basis[6] * high[2];
                    sum += basis[7] * high[3];
                }
                intermediate[row] = sum;
            }
            ReadOnlySpan<double> weights = JpegTransform.Basis;
            for (int y = 0; y < 8; y++)
            {
                int at = y * 8;
                Vector512<double> sum = intermediate[0] * weights[at];
                sum += intermediate[1] * weights[at + 1];
                sum += intermediate[2] * weights[at + 2];
                sum += intermediate[3] * weights[at + 3];
                sum += intermediate[4] * weights[at + 4];
                sum += intermediate[5] * weights[at + 5];
                sum += intermediate[6] * weights[at + 6];
                sum += intermediate[7] * weights[at + 7];
                sum += Vector512.Create(128.5);
                Vector128<short> pixels = Sse2.PackSignedSaturate(
                    Avx.ConvertToVector128Int32WithTruncation(sum.GetLower()),
                    Avx.ConvertToVector128Int32WithTruncation(sum.GetUpper()));
                Sse2.PackUnsignedSaturate(pixels, pixels).GetLower()
                    .CopyTo(output.Slice(y * stride, 8));
            }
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
