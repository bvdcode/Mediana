// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Processing
{
    internal readonly struct PackedYuvMatrix
    {
        private const int FractionBits = 20;
        private const int Half = 1 << (FractionBits - 1);
        private readonly int offset;
        private readonly int scale;
        private readonly int center;
        private readonly int red;
        private readonly int greenCb;
        private readonly int greenCr;
        private readonly int blue;

        internal PackedYuvMatrix(YuvRgbMatrix matrix)
        {
            offset = (int)matrix.LumaOffset;
            center = (int)matrix.ChromaOffset;
            scale = Coefficient(1 / matrix.LumaScale);
            (double r, double gCr, _) = matrix.Convert(offset, center, center + 1);
            (_, double gCb, double b) = matrix.Convert(offset, center + 1, center);
            red = Coefficient(r);
            greenCb = Coefficient(gCb);
            greenCr = Coefficient(gCr);
            blue = Coefficient(b);
        }

        private static int Coefficient(double gain) => checked((int)Math.Round(gain * 255 * (1 << FractionBits)));

        internal void WriteRow(ReadOnlySpan<byte> y, ReadOnlySpan<byte> cb, ReadOnlySpan<byte> cr,
            int subsampling, Span<byte> target, in RgbBytePacking packing)
        {
            int x = 0;
            int position = 0;
            if (Vector256.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                for (; x <= y.Length - 8; x += 8)
                {
                    Vector256<int> luma = (Expand(MemoryMarshal.Read<ulong>(y[x..])) - Vector256.Create(offset)) * scale + Vector256.Create(Half);
                    int index = x / subsampling;
                    Vector256<int> u = Chroma(cb[index..], subsampling) - Vector256.Create(center);
                    Vector256<int> v = Chroma(cr[index..], subsampling) - Vector256.Create(center);
                    Vector256<int> r = Clip(luma + v * red);
                    Vector256<int> g = Clip(luma + u * greenCb + v * greenCr);
                    Vector256<int> b = Clip(luma + u * blue);
                    Vector256<byte> pixels = (r | (g << 8) | (b << 16) | Vector256.Create(unchecked((int)0xff000000))).AsByte();
                    packing.WriteFour(target[position..], pixels.GetLower());
                    packing.WriteFour(target[(position + 4 * packing.Bytes)..], pixels.GetUpper());
                    position += 8 * packing.Bytes;
                }
            }

            for (; x < y.Length; x++)
            {
                int luma = (y[x] - offset) * scale + Half;
                int u = cb[x / subsampling] - center;
                int v = cr[x / subsampling] - center;
                packing.Write(target[position..], Clip(luma + v * red), Clip(luma + u * greenCb + v * greenCr),
                    Clip(luma + u * blue), byte.MaxValue);
                position += packing.Bytes;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Chroma(ReadOnlySpan<byte> row, int subsampling)
        {
            if (subsampling == 1)
            {
                return Expand(MemoryMarshal.Read<ulong>(row));
            }
            Vector128<byte> values = subsampling == 2
                ? Vector128.CreateScalar(MemoryMarshal.Read<uint>(row)).AsByte()
                : Vector128.CreateScalar(MemoryMarshal.Read<ushort>(row)).AsByte();
            Vector128<byte> indices = subsampling == 2
                ? Vector128.Create((byte)0, 0, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0)
                : Vector128.Create((byte)0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0);
            return Expand(Vector128.Shuffle(values, indices).AsUInt64().GetElement(0));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<int> Expand(ulong bytes) =>
            Vector256.WidenLower(Vector256.WidenLower(Vector256.CreateScalar(bytes).AsByte())).AsInt32();

        private static byte Clip(int value) => (byte)Math.Clamp(value >> FractionBits, 0, 255);

        private static Vector256<int> Clip(Vector256<int> values) =>
            Vector256.Clamp(values >> FractionBits, Vector256<int>.Zero, Vector256.Create(255));
    }
}
