// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        internal void WriteIntraChromaDc(int x, int y, bool constrained, ReadOnlySpan<int> dc)
        {
            (bool hasTop, bool hasLeft) = ChromaDcNeighbours(x, y, constrained);
            Span<byte> left = hasLeft ? stackalloc byte[8] : [];
            int stride = Stride(1);
            int start = y * stride + x;
            for (int plane = 1; plane <= 2; plane++)
            {
                Span<byte> pixels = Plane(plane);
                ReadOnlySpan<byte> top = hasTop ? pixels.Slice(start - stride, 8) : [];
                if (hasLeft)
                {
                    for (int row = 0; row < 8; row++)
                    {
                        left[row] = pixels[start + row * stride - 1];
                    }
                }
                H264ChromaDcReconstruction.WriteConstants(top, left, dc.IsEmpty ? [] : dc.Slice((plane - 1) * 4, 4),
                    pixels[start..], stride);
                ClearBlockCounts(plane, x, y, 8, 8);
            }
        }

        internal (bool HasTop, bool HasLeft) ChromaDcNeighbours(int x, int y, bool constrained) =>
            (IsAvailable(x * 2, y * 2 - 1, constrained), IsAvailable(x * 2 - 1, y * 2, constrained));

        internal void WritePairedChromaDc(int x, int y, ReadOnlySpan<byte> prediction, ReadOnlySpan<int> dc)
        {
            (int start, int stride) = SampleLocation(1, x, y);
            if (SampleBytes == 1)
            {
                H264ChromaDcReconstruction.WritePair(prediction, dc, Plane(1)[start..], Plane(2)[start..], stride);
            }
            else
            {
                int blocks = dc.Length / 2;
                ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(prediction);
                for (int plane = 1; plane <= 2; plane++)
                {
                    H264ChromaDcReconstruction.WritePlane(samples[((plane - 1) * ChromaMacroblockSamples)..],
                        dc.Slice((plane - 1) * blocks, blocks), MemoryMarshal.Cast<byte, ushort>(Plane(plane))[start..],
                        stride, MaximumSample);
                }
            }
            ClearBlockCounts(1, x, y, 8, ChromaMacroblockHeight);
            ClearBlockCounts(2, x, y, 8, ChromaMacroblockHeight);
        }
    }
}
