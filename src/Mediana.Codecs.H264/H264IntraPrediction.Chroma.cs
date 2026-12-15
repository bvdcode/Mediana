// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static partial class H264IntraPrediction<TSample> where TSample : unmanaged, IBinaryInteger<TSample>
    {
        public static void Chroma(int mode, ReadOnlySpan<TSample> top, ReadOnlySpan<TSample> left,
            TSample? corner, Span<TSample> output, int height, int maximum)
        {
            if (height is not (8 or 16) || output.Length != 8 * height)
            {
                throw new ArgumentException("Invalid H.264 chroma prediction dimensions.");
            }
            ValidateNeighbours(mode is 2 or 3, mode is 1 or 3, mode == 3, top, left, corner);
            switch (mode)
            {
                case 0:
                    ChromaDc(top, left, output, height, maximum);
                    return;
                case 1:
                    for (int row = 0; row < height; row++)
                    {
                        output.Slice(row * 8, 8).Fill(left[row]);
                    }
                    return;
                case 2:
                    ReadOnlySpan<TSample> rowSamples = top[..8];
                    for (int row = 0; row < height; row++)
                    {
                        rowSamples.CopyTo(output[(row * 8)..]);
                    }
                    return;
                case 3:
                    Plane(top, left, corner!.Value, output, 8, height, 8, maximum);
                    return;
                default:
                    throw new InvalidDataException("Invalid H.264 chroma prediction mode.");
            }
        }

        private static void ChromaDc(ReadOnlySpan<TSample> top, ReadOnlySpan<TSample> left,
            Span<TSample> output, int height, int maximum)
        {
            if (height == 8 && !top.IsEmpty && !left.IsEmpty)
            {
                (int upperLeft, int upperRight, int lowerLeft, int lowerRight) = ChromaDc8Interior(top, left);
                WriteChromaDcBand(output[..32], upperLeft, upperRight);
                WriteChromaDcBand(output[32..], lowerLeft, lowerRight);
                return;
            }

            ReadOnlySpan<TSample> topLeft = top.IsEmpty ? [] : top[..4];
            ReadOnlySpan<TSample> topRight = top.IsEmpty ? [] : top.Slice(4, 4);
            for (int row = 0; row < height; row += 4)
            {
                ReadOnlySpan<TSample> beside = left.IsEmpty ? [] : left.Slice(row, 4);
                (int first, int second) = ChromaDcBand(topLeft, topRight, beside, row == 0, maximum);
                WriteChromaDcBand(output.Slice(row * 8, 32), first, second);
            }
        }

        internal static void WriteChromaDcBand(Span<TSample> band, int first, int second, int stride = 8)
        {
            if (typeof(TSample) == typeof(byte))
            {
                Vector64<byte> row = Vector64.Create((uint)first * 0x01010101u, (uint)second * 0x01010101u).AsByte();
                Span<byte> output = MemoryMarshal.AsBytes(band);
                for (int line = 0; line < 4; line++)
                {
                    row.CopyTo(output[(line * stride)..]);
                }
                return;
            }
            if (typeof(TSample) == typeof(ushort))
            {
                Vector128<ushort> row = Vector128.Create(Vector64.Create((ushort)first), Vector64.Create((ushort)second));
                Span<ushort> output = MemoryMarshal.Cast<TSample, ushort>(band);
                for (int line = 0; line < 4; line++)
                {
                    row.CopyTo(output[(line * stride)..]);
                }
                return;
            }
            for (int line = 0; line < 4; line++)
            {
                int offset = line * stride;
                band.Slice(offset, 4).Fill(TSample.CreateTruncating(first));
                band.Slice(offset + 4, 4).Fill(TSample.CreateTruncating(second));
            }
        }

        internal static (int UpperLeft, int UpperRight, int LowerLeft, int LowerRight) ChromaDc8Interior(
            ReadOnlySpan<TSample> top, ReadOnlySpan<TSample> left)
        {
            int upperLeft = SumFour(top);
            int upperRight = SumFour(top[4..]);
            int leftUpper = SumFour(left);
            int leftLower = SumFour(left[4..]);
            return ((upperLeft + leftUpper + 4) >> 3, (upperRight + 2) >> 2,
                (leftLower + 2) >> 2, (upperRight + leftLower + 4) >> 3);
        }

        internal static int SumFour(ReadOnlySpan<TSample> samples, int stride = 1) =>
            Read(samples, 0) + Read(samples, stride) + Read(samples, 2 * stride) + Read(samples, 3 * stride);

        internal static (int Left, int Right) ChromaDcBand(ReadOnlySpan<TSample> topLeft, ReadOnlySpan<TSample> topRight,
            ReadOnlySpan<TSample> beside, bool firstBand, int maximum) =>
            ChromaDcBand(topLeft.IsEmpty ? null : SumFour(topLeft), topRight.IsEmpty ? null : SumFour(topRight),
                beside.IsEmpty ? null : SumFour(beside), firstBand, maximum);

        internal static (int Left, int Right) ChromaDcBand(int? topLeft, int? topRight, int? beside, bool firstBand, int maximum)
        {
            if (beside is not int left)
            {
                int middle = (maximum + 1) >> 1;
                return (topLeft is int a ? (a + 2) >> 2 : middle, topRight is int b ? (b + 2) >> 2 : middle);
            }
            int side = (left + 2) >> 2;
            int first = firstBand && topLeft is int upper ? (upper + left + 4) >> 3 : side;
            int second = side;
            if (topRight is int right)
            {
                second = firstBand ? (right + 2) >> 2 : (right + left + 4) >> 3;
            }
            return (first, second);
        }
    }
}
