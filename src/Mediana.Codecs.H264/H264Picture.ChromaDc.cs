// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        internal void WriteIntraChromaDc(int x, int y, bool constrained, ReadOnlySpan<int> dc)
        {
            int height = ChromaMacroblockHeight;
            H264ChromaDcEdges edges;
            if (Layout.MacroblockAdaptiveFrameField)
            {
                edges = H264ChromaDcEdges.Mapped(this, 1, x, y, height, constrained);
            }
            else
            {
                (bool top, bool left) = ChromaDcNeighbours(x, y, constrained);
                int stride = Stride(1);
                edges = new(y * stride + x, stride, top, top, left ? -1 : 0);
            }

            int blocks = height / 2;
            for (int plane = 1; plane <= 2; plane++)
            {
                Span<byte> pixels = Plane(plane);
                ReadOnlySpan<int> levels = dc.IsEmpty ? [] : dc.Slice((plane - 1) * blocks, blocks);
                if (SampleBytes == 1)
                {
                    edges.Write<byte>(pixels, pixels[edges.Position..], edges.Pitch, height, levels, MaximumSample);
                }
                else
                {
                    Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(pixels);
                    edges.Write<ushort>(samples, samples[edges.Position..], edges.Pitch, height, levels, MaximumSample);
                }
                ClearBlockCounts(plane, x, y, 8, height);
            }
        }

        private void PredictMappedChromaDc<TSample>(int firstPlane, int planeCount, int x, int y, Span<TSample> output,
            int height, bool constrained) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            H264ChromaDcEdges edges = H264ChromaDcEdges.Mapped(this, firstPlane, x, y, height, constrained);
            for (int index = 0; index < planeCount; index++)
            {
                ReadOnlySpan<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(firstPlane + index));
                edges.Write(pixels, output[(index * height * 8)..], 8, height, [], MaximumSample);
            }
        }

        internal (bool HasTop, bool HasLeft) ChromaDcNeighbours(int x, int y, bool constrained)
        {
            int lumaX = x * 2;
            int lumaY = y * ChromaVerticalScale;
            bool allowSwitching = constrained && HasSwitchingIntra && IsSwitchingIntra(Grid.Address(lumaX, lumaY));
            return (IsAvailable(lumaX, lumaY - 1, constrained, allowSwitching),
                IsAvailable(lumaX - 1, lumaY, constrained, allowSwitching));
        }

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
