// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal static class Av1EncoderBilinearSad
    {
        private const int BlockSide = 8;
        private const int FractionBits = 3;
        private const int Unit = 1 << FractionBits;

        internal static int Measure(ReadOnlySpan<byte> block, ReadOnlySpan<byte> reference, Av1SequenceHeader geometry,
            int x, int y, int column, int row)
        {
            int startX = x + (column >> FractionBits);
            int startY = y + (row >> FractionBits);
            int weightX = column & (Unit - 1);
            int weightY = row & (Unit - 1);
            int extraX = weightX == 0 ? 0 : 1;
            int extraY = weightY == 0 ? 0 : 1;
            if (Vector128.IsHardwareAccelerated && startX >= 0 && startY >= 0 && startX + BlockSide + extraX <= geometry.Width &&
                startY + BlockSide + extraY <= geometry.Height)
            {
                return MeasureInterior(block, reference[(startY * geometry.Stride + startX)..], geometry.Stride, weightX, weightY);
            }

            int sad = 0;
            for (int dy = 0; dy < BlockSide; dy++)
            {
                int row0 = Math.Clamp(startY + dy, 0, geometry.Height - 1) * geometry.Stride;
                int row1 = Math.Clamp(startY + dy + extraY, 0, geometry.Height - 1) * geometry.Stride;
                for (int dx = 0; dx < BlockSide; dx++)
                {
                    int x0 = Math.Clamp(startX + dx, 0, geometry.Width - 1);
                    int x1 = Math.Clamp(startX + dx + extraX, 0, geometry.Width - 1);
                    int top = Blend(reference[row0 + x0], reference[row0 + x1], weightX);
                    int bottom = Blend(reference[row1 + x0], reference[row1 + x1], weightX);
                    sad += Math.Abs(block[dy * BlockSide + dx] - Blend(top, bottom, weightY));
                }
            }
            return sad;
        }

        private static int MeasureInterior(ReadOnlySpan<byte> block, ReadOnlySpan<byte> source, int stride, int weightX, int weightY)
        {
            ref byte input = ref MemoryMarshal.GetReference(block);
            ref byte reference = ref MemoryMarshal.GetReference(source);
            Vector128<ushort> horizontal = Vector128.Create((ushort)weightX);
            Vector128<ushort> vertical = Vector128.Create((ushort)weightY);
            Vector128<ushort> sad = Vector128<ushort>.Zero;
            Vector128<ushort> current = ReadRow(ref reference, weightX, horizontal);
            for (int row = 0; row < BlockSide; row++)
            {
                Vector128<ushort> prediction = current;
                if (weightY != 0)
                {
                    current = ReadRow(ref Unsafe.Add(ref reference, (row + 1) * stride), weightX, horizontal);
                    prediction = Blend(prediction, current, vertical);
                }
                else if (row + 1 < BlockSide)
                {
                    current = ReadRow(ref Unsafe.Add(ref reference, (row + 1) * stride), weightX, horizontal);
                }

                Vector128<ushort> original = ReadSamples(ref Unsafe.Add(ref input, row * BlockSide));
                sad += Vector128.Abs(original.AsInt16() - prediction.AsInt16()).AsUInt16();
            }
            return Vector128.Sum(sad);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> ReadRow(ref byte source, int weight, Vector128<ushort> weights)
        {
            Vector128<ushort> left = ReadSamples(ref source);
            if (weight == 0) { return left; }
            Vector128<ushort> right = ReadSamples(ref Unsafe.Add(ref source, 1));
            return Blend(left, right, weights);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> ReadSamples(ref byte source) =>
            Vector128.WidenLower(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref source)).AsByte());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<ushort> Blend(Vector128<ushort> left, Vector128<ushort> right, Vector128<ushort> weights)
        {
            Vector128<ushort> sum = (left << FractionBits) + (right - left) * weights + Vector128.Create((ushort)(Unit / 2));
            return sum >> FractionBits;
        }

        private static int Blend(int left, int right, int weight) => ((left << FractionBits) + (right - left) * weight + Unit / 2) >> FractionBits;
    }
}
