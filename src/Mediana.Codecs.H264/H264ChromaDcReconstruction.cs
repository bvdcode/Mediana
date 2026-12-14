// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264ChromaDcReconstruction
    {
        internal static void WriteConstants(ReadOnlySpan<byte> top, ReadOnlySpan<byte> left, ReadOnlySpan<int> dc,
            Span<byte> destination, int stride)
        {
            ReadOnlySpan<byte> topLeft = top.IsEmpty ? [] : top[..4];
            ReadOnlySpan<byte> topRight = top.IsEmpty ? [] : top[4..];
            for (int band = 0; band < 2; band++)
            {
                ReadOnlySpan<byte> beside = left.IsEmpty ? [] : left.Slice(band * 4, 4);
                (int first, int second) = H264IntraPrediction<byte>.ChromaDcBand(topLeft, topRight, beside, band == 0, 255);
                if (!dc.IsEmpty)
                {
                    first = Math.Clamp(first + Round(dc[band * 2]), 0, 255);
                    second = Math.Clamp(second + Round(dc[band * 2 + 1]), 0, 255);
                }
                ulong samples = Repeat(first) | (ulong)Repeat(second) << 32;
                for (int row = band * 4; row < (band + 1) * 4; row++)
                {
                    BinaryPrimitives.WriteUInt64LittleEndian(destination[(row * stride)..], samples);
                }
            }
        }

        internal static void WritePair(ReadOnlySpan<byte> prediction, ReadOnlySpan<int> dc,
            Span<byte> blue, Span<byte> red, int stride)
        {
            int blocks = dc.Length / 2;
            int planeSamples = blocks * 16;
            for (int band = 0; band < blocks / 2; band++)
            {
                if (!Vector128.IsHardwareAccelerated)
                {
                    WritePairScalar(prediction, dc, blue, red, stride, band * 4);
                    continue;
                }
                int leftCb = Round(dc[band * 2]);
                int rightCb = Round(dc[band * 2 + 1]);
                int leftCr = Round(dc[band * 2 + blocks]);
                int rightCr = Round(dc[band * 2 + blocks + 1]);
                Vector128<byte> add = Vector128.Create(Repeat(leftCb), Repeat(rightCb), Repeat(leftCr), Repeat(rightCr)).AsByte();
                Vector128<byte> subtract = Vector128.Create(Repeat(-leftCb), Repeat(-rightCb), Repeat(-leftCr), Repeat(-rightCr)).AsByte();
                for (int row = band * 4; row < (band + 1) * 4; row++)
                {
                    int input = row * 8;
                    Vector128<byte> samples = Vector128.Create(MemoryMarshal.Read<ulong>(prediction[input..]),
                        MemoryMarshal.Read<ulong>(prediction[(planeSamples + input)..])).AsByte();
                    Vector128<ulong> result = Vector128.SubtractSaturate(Vector128.AddSaturate(samples, add), subtract).AsUInt64();
                    ulong cb = result.GetElement(0);
                    ulong cr = result.GetElement(1);
                    MemoryMarshal.Write(blue[(row * stride)..], in cb);
                    MemoryMarshal.Write(red[(row * stride)..], in cr);
                }
            }
        }

        private static void WritePairScalar(ReadOnlySpan<byte> prediction, ReadOnlySpan<int> dc,
            Span<byte> blue, Span<byte> red, int stride, int firstRow)
        {
            int blocks = dc.Length / 2;
            int band = firstRow / 4 * 2;
            for (int row = firstRow; row < firstRow + 4; row++)
            {
                for (int column = 0; column < 8; column++)
                {
                    int block = band + column / 4;
                    blue[row * stride + column] = (byte)Math.Clamp(prediction[row * 8 + column] + Round(dc[block]), 0, 255);
                    red[row * stride + column] = (byte)Math.Clamp(prediction[blocks * 16 + row * 8 + column] + Round(dc[blocks + block]), 0, 255);
                }
            }
        }

        internal static void WritePlane(ReadOnlySpan<ushort> prediction, ReadOnlySpan<int> dc,
            Span<ushort> destination, int stride, int maximum)
        {
            Vector128<short> upper = Vector128.Create((short)maximum);
            for (int block = 0; block < dc.Length; block += 2)
            {
                // A correction beyond the sample range saturates every predictor. The sum fits through 14 bits.
                short left = (short)Math.Clamp(Round(dc[block]), -maximum, maximum);
                short right = (short)Math.Clamp(Round(dc[block + 1]), -maximum, maximum);
                Vector128<short> delta = Vector128.Create(Vector64.Create(left), Vector64.Create(right));
                int firstRow = block * 2;
                for (int row = firstRow; row < firstRow + 4; row++)
                {
                    Vector128<short> input = Vector128.Create(prediction[(row * 8)..]).AsInt16();
                    Vector128.Clamp(input + delta, Vector128<short>.Zero, upper).AsUInt16().CopyTo(destination[(row * stride)..]);
                }
            }
        }

        internal static uint PackConstant(int predictor, int scaledDc) => Repeat(predictor + Round(scaledDc));

        private static int Round(int scaledDc) => (int)(((long)scaledDc + 32) >> 6);
        private static uint Repeat(int sample) => (uint)Math.Clamp(sample, 0, byte.MaxValue) * 0x01010101u;
    }
}
