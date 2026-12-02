// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264ChromaModeSearch
    {
        public static int Select(H264Picture target, int x, int y, ReadOnlySpan<byte> source, Span<byte> prediction)
        {
            return Select(target, x, y, source, prediction, out _);
        }

        public static int Select(H264Picture target, int x, int y, ReadOnlySpan<byte> source, Span<byte> prediction, out int best)
        {
            bool left = target.IsInCurrentSlice(x - 1, y);
            bool top = target.IsInCurrentSlice(x, y - 1);
            bool corner = left && top && target.IsInCurrentSlice(x - 1, y - 1);
            if (Vector128.IsHardwareAccelerated && corner)
            {
                Span<byte> topSamples = stackalloc byte[16];
                Span<byte> leftSamples = stackalloc byte[16];
                if (target.TryReadChroma8Neighbours(x, y, topSamples, leftSamples, out byte cbCorner, out byte crCorner))
                {
                    return SelectInterior(source, prediction[..128], topSamples, leftSamples, cbCorner, crCorner, out best);
                }
            }

            Span<byte> candidate = stackalloc byte[128];
            best = int.MaxValue;
            int selected = 0;
            for (int mode = 0; mode < 4; mode++)
            {
                if ((mode == 1 && !left) || (mode == 2 && !top) || (mode == 3 && !corner))
                {
                    continue;
                }
                target.PredictChromaMacroblock(x / 2, y / 2, mode, candidate);
                int difference = H264SampleDifference.SumPackedChroma(source, candidate);
                if (difference < best)
                {
                    best = difference;
                    selected = mode;
                    candidate.CopyTo(prediction);
                    if (best == 0) { break; }
                }
            }
            return selected;
        }

        private static int SelectInterior(ReadOnlySpan<byte> source, Span<byte> prediction,
            ReadOnlySpan<byte> top, ReadOnlySpan<byte> left, byte cbCorner, byte crCorner, out int best)
        {
            (int cbDc, int cbHorizontal, int cbVertical) = MeasureSimple(source[..64], top[..8], left[..8]);
            (int crDc, int crHorizontal, int crVertical) = MeasureSimple(source[64..], top[8..], left[8..]);
            int selected = 0;
            best = cbDc + crDc;
            int horizontal = cbHorizontal + crHorizontal;
            if (horizontal < best)
            {
                best = horizontal;
                selected = 1;
            }
            int vertical = cbVertical + crVertical;
            if (vertical < best)
            {
                best = vertical;
                selected = 2;
            }
            if (best != 0)
            {
                PredictInterior(3, prediction, top, left, cbCorner, crCorner);
                int plane = H264SampleDifference.SumPackedChroma(source, prediction);
                if (plane < best)
                {
                    best = plane;
                    return 3;
                }
            }
            PredictInterior(selected, prediction, top, left, cbCorner, crCorner);
            return selected;
        }

        private static void PredictInterior(int mode, Span<byte> prediction, ReadOnlySpan<byte> top,
            ReadOnlySpan<byte> left, byte cbCorner, byte crCorner)
        {
            H264IntraPrediction<byte>.Chroma(mode, top[..8], left[..8], cbCorner, prediction[..64], 8, byte.MaxValue);
            H264IntraPrediction<byte>.Chroma(mode, top[8..], left[8..], crCorner, prediction[64..], 8, byte.MaxValue);
        }

        private static (int Dc, int Horizontal, int Vertical) MeasureSimple(ReadOnlySpan<byte> source,
            ReadOnlySpan<byte> top, ReadOnlySpan<byte> left)
        {
            (int upperLeft, int upperRight, int lowerLeft, int lowerRight) =
                H264IntraPrediction<byte>.ChromaDc8Interior(top, left);
            Vector128<byte> upper = RepeatDcRows((byte)upperLeft, (byte)upperRight);
            Vector128<byte> lower = RepeatDcRows((byte)lowerLeft, (byte)lowerRight);
            Vector64<byte> topRow = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(top));
            Vector128<byte> vertical = Vector128.Create(topRow, topRow);
            ref byte input = ref MemoryMarshal.GetReference(source);
            Vector128<ushort> dcCost = Vector128<ushort>.Zero;
            Vector128<ushort> horizontalCost = Vector128<ushort>.Zero;
            Vector128<ushort> verticalCost = Vector128<ushort>.Zero;
            const ulong repeatByte = 0x0101010101010101UL;
            for (int row = 0; row < 8; row += 2)
            {
                Vector128<byte> pixels = Vector128.LoadUnsafe(ref input, (nuint)(row * 8));
                Vector128<byte> horizontal = Vector128.Create(left[row] * repeatByte, left[row + 1] * repeatByte).AsByte();
                dcCost += H264SampleDifference.Accumulate16(pixels, row < 4 ? upper : lower);
                horizontalCost += H264SampleDifference.Accumulate16(pixels, horizontal);
                verticalCost += H264SampleDifference.Accumulate16(pixels, vertical);
            }
            return (H264SampleDifference.Total(dcCost), H264SampleDifference.Total(horizontalCost),
                H264SampleDifference.Total(verticalCost));
        }

        private static Vector128<byte> RepeatDcRows(byte left, byte right)
        {
            const uint repeatByte = 0x01010101U;
            ulong row = (left * repeatByte) | ((ulong)(right * repeatByte) << 32);
            return Vector128.Create(row).AsByte();
        }
    }
}
