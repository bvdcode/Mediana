// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static partial class H264LumaInterpolation
    {
        private static void FilterHalfBlock(ReadOnlySpan<byte> samples, int stride, int origin, int tapStride,
            int width, int height, int outputStride, Span<byte> output, bool average)
        {
            for (int row = 0; row < height; row++)
            {
                int start = origin + row * stride - FirstTap * tapStride;
                int destination = row * outputStride;
                int column = 0;
                if (Avx2.IsSupported)
                {
                    for (; column <= width - Vector256<short>.Count; column += Vector256<short>.Count)
                    {
                        Vector256<short> sum = H264LumaFilter.Sum16(samples, start + column, tapStride);
                        Write8(output, destination + column, H264LumaFilter.Half8(sum.GetLower()), average);
                        Write8(output, destination + column + Vector128<short>.Count,
                            H264LumaFilter.Half8(sum.GetUpper()), average);
                    }
                }
                for (; column <= width - Vector64<byte>.Count; column += Vector64<byte>.Count)
                {
                    Vector128<byte> value = H264LumaFilter.Half8(H264LumaFilter.Sum8(samples, start + column, tapStride));
                    Write8(output, destination + column, value, average);
                }
                if (column <= width - Vector128<int>.Count)
                {
                    Vector128<byte> value = H264LumaFilter.Half8(H264LumaFilter.Sum4(samples, start + column, tapStride));
                    Write4(output, destination + column, value, average);
                    column += Vector128<int>.Count;
                }
                for (; column < width; column++)
                {
                    int value = Half(H264LumaFilter.Sum(samples, start + column, tapStride));
                    WriteSample(output, destination + column, value, average);
                }
            }
        }

        private static void PrepareHorizontal(ReadOnlySpan<byte> samples, int stride, int width, int height, Span<short> horizontal)
        {
            for (int row = 0; row < height + Padding; row++)
            {
                int column = 0;
                if (Avx2.IsSupported)
                {
                    for (; column <= width - Vector256<short>.Count; column += Vector256<short>.Count)
                    {
                        H264LumaFilter.Sum16(samples, row * stride + column, 1)
                            .StoreUnsafe(ref MemoryMarshal.GetReference(horizontal),
                                (nuint)(row * width + column));
                    }
                }
                for (; column <= width - Vector128<short>.Count; column += Vector128<short>.Count)
                {
                    Vector128<short> sum = H264LumaFilter.Sum8(samples, row * stride + column, 1);
                    sum.StoreUnsafe(ref MemoryMarshal.GetReference(horizontal), (nuint)(row * width + column));
                }
                if (column <= width - Vector128<int>.Count)
                {
                    Vector128<short> sum = H264LumaFilter.Sum4(samples, row * stride + column, 1);
                    sum.GetLower().StoreUnsafe(ref MemoryMarshal.GetReference(horizontal), (nuint)(row * width + column));
                    column += Vector128<int>.Count;
                }
                for (; column < width; column++)
                {
                    horizontal[row * width + column] = (short)HorizontalSum(samples, row * stride + column);
                }
            }
        }

        private static void FilterDiagonalBlock(ReadOnlySpan<short> horizontal, int width, int height, int outputStride, Span<byte> output)
        {
            for (int row = 0; row < height; row++)
            {
                int column = 0;
                for (; column <= width - Vector64<byte>.Count; column += Vector64<byte>.Count)
                {
                    H264VectorSamples.Write8(output, row * outputStride + column, H264LumaFilter.Diagonal8(horizontal, width, row * width + column));
                }
                if (column <= width - Vector128<int>.Count)
                {
                    Write4(output, row * outputStride + column, H264LumaFilter.Diagonal4Samples(horizontal, width, row * width + column), false);
                    column += Vector128<int>.Count;
                }
                for (; column < width; column++)
                {
                    output[row * outputStride + column] = (byte)H264LumaFilter.Diagonal(horizontal, width, row * width + column);
                }
            }
        }

        private static void AverageHorizontalBlock(ReadOnlySpan<short> horizontal, int width, int firstRow,
            int height, int outputStride, Span<byte> output)
        {
            for (int row = 0; row < height; row++)
            {
                int start = (row + firstRow) * width;
                int column = 0;
                for (; column <= width - Vector128<short>.Count; column += Vector128<short>.Count)
                {
                    Vector128<short> values = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(horizontal), (nuint)(start + column));
                    Write8(output, row * outputStride + column, H264LumaFilter.Half8(values), true);
                }
                if (column <= width - Vector128<int>.Count)
                {
                    Vector128<short> values = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(horizontal), (nuint)(start + column)).ToVector128();
                    Vector128<byte> value = H264LumaFilter.Half8(values);
                    Write4(output, row * outputStride + column, value, true);
                    column += Vector128<int>.Count;
                }
                for (; column < width; column++)
                {
                    WriteSample(output, row * outputStride + column, Half(horizontal[start + column]), true);
                }
            }
        }

        private static void AverageIntegerBlock(ReadOnlySpan<byte> samples, int stride, int origin,
            int width, int height, int outputStride, Span<byte> output)
        {
            for (int row = 0; row < height; row++)
            {
                int column = 0;
                for (; column <= width - Vector64<byte>.Count; column += Vector64<byte>.Count)
                {
                    Vector128<byte> value = H264VectorSamples.Read8(samples, origin + row * stride + column);
                    Write8(output, row * outputStride + column, value, true);
                }
                if (column <= width - Vector128<int>.Count)
                {
                    uint value = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetReference(samples), origin + row * stride + column));
                    Write4(output, row * outputStride + column, Vector128.CreateScalar(value).AsByte(), true);
                    column += Vector128<int>.Count;
                }
                for (; column < width; column++)
                {
                    WriteSample(output, row * outputStride + column, samples[origin + row * stride + column], true);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write8(Span<byte> output, int position, Vector128<byte> value, bool average)
        {
            if (average)
            {
                value = H264SampleAverage.Rounded(value, H264VectorSamples.Read8(output, position));
            }
            H264VectorSamples.Write8(output, position, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write4(Span<byte> output, int position, Vector128<byte> value, bool average)
        {
            ref byte destination = ref Unsafe.Add(ref MemoryMarshal.GetReference(output), position);
            if (average)
            {
                Vector128<byte> previous = Vector128.CreateScalar(Unsafe.ReadUnaligned<uint>(ref destination)).AsByte();
                value = H264SampleAverage.Rounded(value, previous);
            }
            Unsafe.WriteUnaligned(ref destination, value.AsUInt32().ToScalar());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteSample(Span<byte> output, int position, int value, bool average)
        {
            output[position] = (byte)(average ? Average(output[position], value) : value);
        }
    }
}
