// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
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
            int subsampling, Span<byte> target, in RgbBytePacking packing, int pairedCb)
        {
            int shift = BitOperations.TrailingZeroCount((uint)subsampling);
            int x = 0;
            int position = 0;
            if (Vector.IsHardwareAccelerated && BitConverter.IsLittleEndian && Vector<int>.Count is 4 or 8)
            {
                for (; x <= y.Length - Vector<int>.Count; x += Vector<int>.Count)
                {
                    Vector<int> luma = (Luma(y[x..]) - Vector.Create(offset)) * scale + Vector.Create(Half);
                    int index = x >> shift;
                    Vector<int> u, v;
                    if (pairedCb < 0)
                    {
                        u = Chroma(cb[index..], subsampling);
                        v = Chroma(cr[index..], subsampling);
                    }
                    else
                    {
                        Vector128<byte> pairs = Vector<int>.Count == 8
                            ? Vector128.CreateScalar(MemoryMarshal.Read<ulong>(cb[x..])).AsByte()
                            : Vector128.CreateScalar(MemoryMarshal.Read<uint>(cb[x..])).AsByte();
                        Vector128<byte> order = Vector128.Create((byte)0, 0, 2, 2, 4, 4, 6, 6, 0, 0, 0, 0, 0, 0, 0, 0);
                        u = Expand(Vector128.Shuffle(pairs, order + Vector128.Create((byte)pairedCb)));
                        v = Expand(Vector128.Shuffle(pairs, order + Vector128.Create((byte)(1 - pairedCb))));
                    }
                    u -= Vector.Create(center);
                    v -= Vector.Create(center);
                    Vector<int> r = Clip(luma + v * red);
                    Vector<int> g = Clip(luma + u * greenCb + v * greenCr);
                    Vector<int> b = Clip(luma + u * blue);
                    Vector<int> pixels = r | (g << 8) | (b << 16) | Vector.Create(unchecked((int)0xff000000));
                    packing.WriteFour(target[position..], pixels.AsVector128().AsByte());
                    if (Vector<int>.Count == 8)
                    {
                        packing.WriteFour(target[(position + 4 * packing.Bytes)..], pixels.AsVector256().GetUpper().AsByte());
                    }
                    position += Vector<int>.Count * packing.Bytes;
                }
            }

            for (; x < y.Length; x++)
            {
                int luma = (y[x] - offset) * scale + Half;
                int pair = x & ~1;
                int u = (pairedCb < 0 ? cb[x >> shift] : cb[pair + pairedCb]) - center;
                int v = (pairedCb < 0 ? cr[x >> shift] : cb[pair + 1 - pairedCb]) - center;
                packing.Write(target[position..], Clip(luma + v * red), Clip(luma + u * greenCb + v * greenCr),
                    Clip(luma + u * blue), byte.MaxValue);
                position += packing.Bytes;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Chroma(ReadOnlySpan<byte> row, int subsampling)
        {
            if (subsampling == 1)
            {
                return Luma(row);
            }
            if (subsampling == 2)
            {
                Vector128<byte> pairs = Vector<int>.Count == 8
                    ? Vector128.CreateScalar(MemoryMarshal.Read<uint>(row)).AsByte()
                    : Vector128.CreateScalar(MemoryMarshal.Read<ushort>(row)).AsByte();
                Vector128<byte> order = Vector128.Create((byte)0, 0, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0);
                return Expand(Vector128.Shuffle(pairs, order));
            }
            if (Vector<int>.Count == 4)
            {
                return Vector.Create((int)row[0]);
            }
            return Vector256.Create(Vector128.Create((int)row[0]), Vector128.Create((int)row[1])).AsVector();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Luma(ReadOnlySpan<byte> row) => Vector<int>.Count == 8
            ? Expand(Vector128.CreateScalar(MemoryMarshal.Read<ulong>(row)).AsByte())
            : Expand(Vector128.CreateScalar(MemoryMarshal.Read<uint>(row)).AsByte());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Expand(Vector128<byte> bytes) =>
            Vector.AsVectorInt32(Vector.WidenLower(Vector.WidenLower(bytes.AsVector())));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Clip(int value) => (byte)Math.Clamp(value >> FractionBits, 0, 255);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<int> Clip(Vector<int> values) =>
            Vector.Clamp(values >> FractionBits, Vector<int>.Zero, Vector.Create(255));
    }
}
