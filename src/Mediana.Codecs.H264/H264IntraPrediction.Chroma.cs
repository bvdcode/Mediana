// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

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

        internal static void WriteChromaDcBand(Span<TSample> band, int first, int second)
        {
            TSample a = TSample.CreateTruncating(first);
            TSample b = TSample.CreateTruncating(second);
            for (int offset = 0; offset < band.Length; offset += 8)
            {
                band.Slice(offset, 4).Fill(a);
                band.Slice(offset + 4, 4).Fill(b);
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

        private static int SumFour(ReadOnlySpan<TSample> samples) =>
            Read(samples, 0) + Read(samples, 1) + Read(samples, 2) + Read(samples, 3);

        internal static (int Left, int Right) ChromaDcBand(ReadOnlySpan<TSample> topLeft, ReadOnlySpan<TSample> topRight,
            ReadOnlySpan<TSample> beside, bool firstBand, int maximum) =>
            (Dc(!firstBand && !beside.IsEmpty ? [] : topLeft, beside, maximum),
                Dc(topRight, firstBand && !topRight.IsEmpty ? [] : beside, maximum));
    }
}
