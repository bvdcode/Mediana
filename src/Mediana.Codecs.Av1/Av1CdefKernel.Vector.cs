// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal static partial class Av1CdefKernel
    {
        private static void FilterInterior<T>(ReadOnlySpan<T> source, Span<T> output, int stride, int x0,
            int y0, int width, int height, int primary, int secondary, int primaryShift, int secondaryShift,
            int primaryParity, int direction, ReadOnlySpan<sbyte> rows, ReadOnlySpan<sbyte> columns) where T : unmanaged
        {
            int primaryIndex = direction * 2;
            int firstSecondaryIndex = ((direction + 6) & 7) * 2;
            int secondSecondaryIndex = ((direction + 2) & 7) * 2;
            Span<int> offsets = stackalloc int[6];
            for (int tap = 0; tap < 2; tap++)
            {
                offsets[tap * 3] = rows[primaryIndex + tap] * stride + columns[primaryIndex + tap];
                offsets[tap * 3 + 1] = rows[firstSecondaryIndex + tap] * stride + columns[firstSecondaryIndex + tap];
                offsets[tap * 3 + 2] = rows[secondSecondaryIndex + tap] * stride + columns[secondSecondaryIndex + tap];
            }

            Vector128<short> primaryStrength = Vector128.Create((short)primary);
            Vector128<short> secondaryStrength = Vector128.Create((short)secondary);
            Vector128<short> rounding = Vector128.Create((short)8);
            for (int y = 0; y < height; y++)
            {
                int start = (y + 2) * stride + x0;
                Vector128<short> value = Load(source, start, width);
                Vector128<short> minimum = value;
                Vector128<short> maximum = value;
                Vector128<short> sum = Vector128<short>.Zero;
                for (int tap = 0; tap < 2; tap++)
                {
                    Vector128<short> primaryWeight = Vector128.Create((short)(primaryParity != 0 ? 3 : 4 - 2 * tap));
                    Vector128<short> secondaryWeight = Vector128.Create((short)(2 - tap));
                    AddPair(source, start, width, offsets[tap * 3], value, primaryStrength, primaryShift,
                        primaryWeight, ref sum, ref minimum, ref maximum);
                    AddPair(source, start, width, offsets[tap * 3 + 1], value, secondaryStrength, secondaryShift,
                        secondaryWeight, ref sum, ref minimum, ref maximum);
                    AddPair(source, start, width, offsets[tap * 3 + 2], value, secondaryStrength, secondaryShift,
                        secondaryWeight, ref sum, ref minimum, ref maximum);
                }

                Vector128<short> sign = Vector128.ShiftRightArithmetic(sum, 15);
                Vector128<short> filtered = value + Vector128.ShiftRightArithmetic(sum + rounding + sign, 4);
                Store(output, (y0 + y) * stride + x0, width, Vector128.Min(Vector128.Max(filtered, minimum), maximum));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddPair<T>(ReadOnlySpan<T> source, int index, int side, int offset,
            Vector128<short> value, Vector128<short> strength, int shift, Vector128<short> weight,
            ref Vector128<short> sum, ref Vector128<short> minimum, ref Vector128<short> maximum) where T : unmanaged
        {
            Vector128<short> forward = Load(source, index + offset, side);
            Vector128<short> backward = Load(source, index - offset, side);
            sum += (Constrain(forward - value, strength, shift) + Constrain(backward - value, strength, shift)) * weight;
            minimum = Vector128.Min(minimum, Vector128.Min(forward, backward));
            maximum = Vector128.Max(maximum, Vector128.Max(forward, backward));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Constrain(Vector128<short> difference, Vector128<short> strength, int shift)
        {
            Vector128<short> magnitude = Vector128.Abs(difference);
            Vector128<short> limit = Vector128.Max(Vector128<short>.Zero,
                strength - Vector128.ShiftRightArithmetic(magnitude, shift));
            Vector128<short> clipped = Vector128.Min(magnitude, limit);
            Vector128<short> sign = Vector128.ShiftRightArithmetic(difference, 15);
            return (clipped ^ sign) - sign;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<short> Load<T>(ReadOnlySpan<T> source, int index, int side) where T : unmanaged
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(source.Slice(index, side));
            if (typeof(T) == typeof(byte))
            {
                Vector64<byte> pixels = side == 8
                    ? MemoryMarshal.Read<Vector64<byte>>(bytes)
                    : Vector64.CreateScalar(MemoryMarshal.Read<uint>(bytes)).AsByte();
                return Vector128.WidenLower(pixels.ToVector128()).AsInt16();
            }

            return side == 8
                ? MemoryMarshal.Read<Vector128<short>>(bytes)
                : MemoryMarshal.Read<Vector64<short>>(bytes).ToVector128();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store<T>(Span<T> output, int index, int side, Vector128<short> value) where T : unmanaged
        {
            Span<byte> bytes = MemoryMarshal.AsBytes(output.Slice(index, side));
            if (typeof(T) == typeof(byte))
            {
                Vector128<byte> pixels = Vector128.Narrow(value.AsUInt16(), Vector128<ushort>.Zero);
                if (side == 8)
                {
                    MemoryMarshal.Write(bytes, pixels.GetLower());
                }
                else
                {
                    MemoryMarshal.Write(bytes, pixels.AsUInt32().ToScalar());
                }
            }
            else if (side == 8)
            {
                MemoryMarshal.Write(bytes, value);
            }
            else
            {
                MemoryMarshal.Write(bytes, value.GetLower());
            }
        }
    }
}
