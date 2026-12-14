// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Jpeg
{
    internal readonly ref partial struct JpegInverseTransform(Span<double> scratch)
    {
        internal const int WorkspaceSize = 64;
        private readonly Span<double> workspace = scratch[..WorkspaceSize];

        private static readonly double[] BasisByFrequency = TransposeBasis();

        internal void Write(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            if (!coefficients[8..64].ContainsAnyExcept(0))
            {
                if (!coefficients[1..8].ContainsAnyExcept(0))
                {
                    WriteConstant(coefficients[0] * quantization[0], output, stride, 8);
                    return;
                }
                if (Avx2.IsSupported && Vector<double>.Count == 4)
                {
                    WriteRepeatedRow(coefficients, quantization, output, stride);
                    return;
                }
            }
            if (Avx2.IsSupported && Vector<double>.Count == 4)
            {
                WriteWide(coefficients, quantization, output, stride);
                return;
            }
            if (Sse2.IsSupported && Vector<double>.Count == 2)
            {
                WritePairs(coefficients, quantization, output, stride);
                return;
            }
            if (Vector.IsHardwareAccelerated)
            {
                WriteVector(coefficients, quantization, output, stride);
                return;
            }
            WriteScalar(coefficients, quantization, output, stride);
        }

        private void WriteVector(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            int vectorsPerRow = 8 / Vector<double>.Count;
            Span<Vector<double>> intermediate = MemoryMarshal.Cast<double, Vector<double>>(workspace);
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

        private void WriteScalar(ReadOnlySpan<int> coefficients, ReadOnlySpan<int> quantization,
            Span<byte> output, int stride)
        {
            Span<double> intermediate = workspace;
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
