// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Jbig2
{
    internal class Bitmap
    {
        internal Bitmap(int width, int height, DecodeBudget budget, int fill = 0)
        {
            if (width < 0 || height < 0 || (long)width * height > budget.Options.MaximumPixels)
            {
                throw new InvalidDataException("JBIG2 bitmap exceeds MaximumPixels.");
            }

            Width = width;
            Height = height;
            Stride = checked((width + 7) / 8);
            int size = checked(Stride * height);
            budget.Allocate(size);
            Data = new byte[size];
            if (fill != 0)
            {
                Array.Fill(Data, (byte)255);
                ClearPadding();
            }
        }

        internal int Width { get; }
        internal int Height { get; }
        internal int Stride { get; }
        internal byte[] Data { get; }

        internal int Get(int x, int y) => (uint)x < Width && (uint)y < Height ? (Data[(y * Stride) + (x >> 3)] >> (7 - (x & 7))) & 1 : 0;
        internal void Set(int x, int y, int value)
        {
            int index = (y * Stride) + (x >> 3), mask = 128 >> (x & 7);
            Data[index] = (byte)((Data[index] & ~mask) | (value == 0 ? 0 : mask));
        }

        internal void CopyRow(int y)
        {
            if (y > 0)
            {
                Data.AsSpan((y - 1) * Stride, Stride).CopyTo(Data.AsSpan(y * Stride, Stride));
            }
        }

        internal void ClearPadding()
        {
            if ((Width & 7) == 0)
            {
                return;
            }

            for (int y = 0; y < Height; y++)
            {
                Data[((y + 1) * Stride) - 1] &= (byte)(255 << (8 - (Width & 7)));
            }
        }

        internal void Compose(Bitmap source, long x, long y, int op, DecodeBudget budget)
        {
            if ((uint)op > 4)
            {
                throw new InvalidDataException("Invalid JBIG2 combination operator.");
            }

            if (x >= Width || y >= Height || x + source.Width <= 0 || y + source.Height <= 0)
            {
                return;
            }

            int left = (int)Math.Max(0, x), top = (int)Math.Max(0, y);
            long right = Math.Min(Width, x + source.Width), bottom = Math.Min(Height, y + source.Height);
            if (left >= right || top >= bottom)
            {
                return;
            }

            budget.Work((right - left) * (bottom - top));
            int byteCount = (left % 8 == 0 && (left - x) % 8 == 0 && (!ReferenceEquals(this, source) || x == 0 && y == 0))
                ? (int)((right - left) / 8) : 0;
            int tail = left + byteCount * 8;
            for (int row = top; row < bottom; row++)
            {
                budget.Cancellation.ThrowIfCancellationRequested();
                if (byteCount != 0)
                {
                    ReadOnlySpan<byte> input = source.Data.AsSpan((int)(row - y) * source.Stride + (int)((left - x) / 8), byteCount);
                    Span<byte> output = Data.AsSpan(row * Stride + left / 8, byteCount);
                    ComposePacked(input, output, op);
                }

                for (int col = tail; col < right; col++)
                {
                    int a = Get(col, row), b = source.Get((int)(col - x), (int)(row - y));
                    int value = op switch
                    {
                        0 => a | b,
                        1 => a & b,
                        2 => a ^ b,
                        3 => 1 ^ a ^ b,
                        _ => b
                    };
                    Set(col, row, value);
                }
            }
        }

        private static void ComposePacked(ReadOnlySpan<byte> input, Span<byte> output, int op)
        {
            if (op == 4)
            {
                input.CopyTo(output);
                return;
            }

            ReadOnlySpan<Vector<byte>> source = MemoryMarshal.Cast<byte, Vector<byte>>(input);
            Span<Vector<byte>> destination = MemoryMarshal.Cast<byte, Vector<byte>>(output);
            int length = Vector.IsHardwareAccelerated ? source.Length : 0;
            for (int i = 0; i < length; i++)
            {
                Vector<byte> a = destination[i], b = source[i];
                destination[i] = op switch
                {
                    0 => a | b,
                    1 => a & b,
                    2 => a ^ b,
                    3 => ~(a ^ b),
                    _ => throw new InvalidDataException("Invalid JBIG2 combination operator.")
                };
            }

            for (int i = length * Vector<byte>.Count; i < input.Length; i++)
            {
                output[i] = op switch
                {
                    0 => (byte)(output[i] | input[i]),
                    1 => (byte)(output[i] & input[i]),
                    2 => (byte)(output[i] ^ input[i]),
                    3 => (byte)~(output[i] ^ input[i]),
                    _ => throw new InvalidDataException("Invalid JBIG2 combination operator.")
                };
            }
        }

        internal Bitmap Slice(int x, int width, DecodeBudget budget)
        {
            Bitmap? result = new Bitmap(width, Height, budget);
            result.Compose(this, -x, 0, 4, budget);
            return result;
        }
    }
}
