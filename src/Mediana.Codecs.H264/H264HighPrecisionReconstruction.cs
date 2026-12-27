// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264HighPrecisionReconstruction
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<short> AddClipped(Vector128<short> prediction, Vector128<short> residual, int maximum)
        {
            // Clipping the signed intermediate is exact for H.264 predictions of at most 14 bits.
            Vector128<short> sum = Vector128.AddSaturate(prediction, residual);
            return Vector128.Clamp(sum, Vector128<short>.Zero, Vector128.Create((short)maximum));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Write8Row(ReadOnlySpan<ushort> prediction, Vector128<int> left, Vector128<int> right,
            Span<ushort> destination, int maximum)
        {
            Vector128<short> predicted = MemoryMarshal.Read<Vector128<short>>(MemoryMarshal.AsBytes(prediction));
            Vector128<short> residual = Vector128.NarrowWithSaturation(left, right);
            AddClipped(predicted, residual, maximum).AsUInt16().CopyTo(destination);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Write4Row(ReadOnlySpan<ushort> prediction, Vector128<int> residual,
            Span<ushort> destination, int maximum)
        {
            Vector64<short> predicted = MemoryMarshal.Read<Vector64<short>>(MemoryMarshal.AsBytes(prediction));
            Vector128<short> delta = Vector128.NarrowWithSaturation(residual, Vector128<int>.Zero);
            AddClipped(predicted.ToVector128(), delta, maximum).GetLower().AsUInt16().CopyTo(destination);
        }

        public static void Write(ReadOnlySpan<ushort> prediction, int predictionStride, ReadOnlySpan<int> residual, int size,
            Span<ushort> output, int stride, int maximum)
        {
            if (Vector128.IsHardwareAccelerated && size is 4 or 8 or 16)
            {
                ref int residualReference = ref MemoryMarshal.GetReference(residual);
                for (int row = 0; row < size; row++)
                {
                    int offset = row * size;
                    ReadOnlySpan<ushort> rowPrediction = prediction[(row * predictionStride)..];
                    Span<ushort> destination = output[(row * stride)..];
                    if (size == 4)
                    {
                        Write4Row(rowPrediction, Vector128.LoadUnsafe(ref residualReference, (nuint)offset), destination, maximum);
                        continue;
                    }
                    Write8Row(rowPrediction,
                        Vector128.LoadUnsafe(ref residualReference, (nuint)offset),
                        Vector128.LoadUnsafe(ref residualReference, (nuint)(offset + 4)), destination, maximum);
                    if (size == 16)
                    {
                        Write8Row(rowPrediction[8..],
                            Vector128.LoadUnsafe(ref residualReference, (nuint)(offset + 8)),
                            Vector128.LoadUnsafe(ref residualReference, (nuint)(offset + 12)), destination[8..], maximum);
                    }
                }
                return;
            }
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                {
                    int index = row * size + column;
                    output[row * stride + column] = (ushort)Math.Clamp((long)prediction[row * predictionStride + column] + residual[index], 0, maximum);
                }
            }
        }
    }
}
