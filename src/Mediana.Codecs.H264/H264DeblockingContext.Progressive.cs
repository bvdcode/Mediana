// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264DeblockingContext
    {
        private const uint AllEdges = 0xffff;
        private const uint BorderEdge = 0x000f;
        private const uint EightByEightEdges = 0x0f0f;

        public void FillRasterStrengths(int x, int y, int firstVertical, int firstHorizontal, int edgeStep,
            scoped Span<byte> vertical, scoped Span<byte> horizontal)
        {
            if (!Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian || picture.HasSwitchingSlices ||
                (flags[address] & H264MacroblockFlags.StationarySkip) != 0)
            {
                FillStrengths(x, y, true, firstVertical, edgeStep, vertical);
                FillStrengths(x, y, false, firstHorizontal, edgeStep, horizontal);
                return;
            }

            int first = y / 4 * stride + x / 4;
            uint inter = ReadInterMask(first);
            uint residual = inter == 0 ? 0 : ReadResidualMask(address, first);
            FillRasterDirection(first, H264DeblockingGrid.Transpose(inter), H264DeblockingGrid.Transpose(residual),
                true, firstVertical, edgeStep, vertical);
            FillRasterDirection(first, inter, residual, false, firstHorizontal, edgeStep, horizontal);
        }

        private void FillRasterDirection(int first, uint inter, uint residual, bool vertical, int firstEdge,
            int edgeStep, scoped Span<byte> strengths)
        {
            int offset = vertical ? 1 : stride;
            int neighbour = address - (vertical ? 1 : columns);
            uint motionEdges = FillBoundaryMasks(neighbour, first - offset * 4, inter, residual, vertical,
                firstEdge, edgeStep, !vertical && picture.Layout.IsField, strengths);
            if (motionEdges == 0)
            {
                return;
            }

            uniformPrediction = null;
            uniformValidated = false;
            uint interiorMotion = motionEdges & ~BorderEdge;
            if (interiorMotion != 0)
            {
                int segment = BitOperations.TrailingZeroCount(interiorMotion);
                int current = EdgePosition(first, segment, vertical);
                if (UniformPrediction(current - offset, vertical))
                {
                    motionEdges &= BorderEdge;
                }
            }

            while (motionEdges != 0)
            {
                int segment = BitOperations.TrailingZeroCount(motionEdges);
                int current = EdgePosition(first, segment, vertical);
                strengths[segment] = (byte)ReadPredictionStrength(current - offset, current, vertical, segment < 4);
                motionEdges &= motionEdges - 1;
            }
        }

        private readonly uint FillBoundaryMasks(int neighbour, int previousFirst, uint inter, uint residual,
            bool vertical, int firstEdge, int edgeStep, bool fieldBorder, scoped Span<byte> strengths)
        {
            if (inter == 0)
            {
                const uint Interior = 0x03030303;
                uint border = firstEdge != 0 ? 0u : fieldBorder ? Interior : 0x04040404;
                uint shortEdge = edgeStep == 8 ? 0u : Interior;
                Vector128.Create(border, shortEdge, Interior, shortEdge).AsByte().CopyTo(strengths);
                return 0;
            }
            uint available = edgeStep == 8 ? EightByEightEdges : AllEdges;
            uint neighbourInter = 0;
            uint neighbourResidual = 0;
            int offset = vertical ? 1 : stride;
            if (firstEdge != 0)
            {
                available &= ~BorderEdge;
            }
            else if ((inter & BorderEdge) != 0)
            {
                neighbourInter = ReadInterBorder(previousFirst + 3 * offset, vertical ? stride : 1);
                if ((neighbourInter & inter) != 0)
                {
                    uint previous = ReadResidualMask(neighbour, previousFirst);
                    neighbourResidual = (vertical ? H264DeblockingGrid.Transpose(previous) : previous) >> 12;
                }
            }

            // Each nibble contains four segments of one edge, starting with the macroblock border.
            uint interEdges = inter & ((inter << 4) | neighbourInter);
            uint intraEdges = available & ~interEdges;
            uint codedEdges = available & interEdges & (residual | (residual << 4) | neighbourResidual);
            Vector128<byte> intraStrengths = fieldBorder ? Vector128.Create((byte)3)
                : Vector128.Create((byte)4, 4, 4, 4, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3);
            ((H264DeblockingGrid.Expand(intraEdges) & intraStrengths) |
                (H264DeblockingGrid.Expand(codedEdges) & Vector128.Create((byte)2))).CopyTo(strengths);

            return available & ~(intraEdges | codedEdges);
        }

        private readonly int EdgePosition(int first, int segment, bool vertical)
        {
            int edge = segment / 4;
            int lane = segment % 4;
            return first + (vertical ? lane * stride + edge : edge * stride + lane);
        }

        private readonly uint ReadInterMask(int first) =>
            Vector128.Equals(ReadFlagGrid(modes, first), Vector128.Create(H264Picture.InterMode)).ExtractMostSignificantBits();

        private readonly uint ReadInterBorder(int first, int step)
        {
            uint mask = 0;
            for (int lane = 0; lane < 4; lane++)
            {
                if (modes[first + lane * step] == H264Picture.InterMode)
                {
                    mask |= 1u << lane;
                }
            }
            return mask;
        }

        private readonly uint ReadResidualMask(int macroblock, int first)
        {
            if (!packedResiduals.IsEmpty)
            {
                return packedResiduals[macroblock] & H264CodedBlockFlags.Luma;
            }

            uint mask = ~Vector128.Equals(ReadFlagGrid(counts, first), Vector128<byte>.Zero)
                .ExtractMostSignificantBits() & H264CodedBlockFlags.Luma;
            if ((flags[macroblock] & H264MacroblockFlags.Transform8x8) != 0)
            {
                uint pairedColumns = mask | ((mask & 0x5555u) << 1) | ((mask & 0xaaaau) >> 1);
                mask = pairedColumns | ((pairedColumns & 0x0f0fu) << 4) | ((pairedColumns & 0xf0f0u) >> 4);
            }
            return mask;
        }

        private readonly Vector128<byte> ReadFlagGrid(ReadOnlySpan<byte> values, int first) => Vector128.Create(
            MemoryMarshal.Read<uint>(values[first..]), MemoryMarshal.Read<uint>(values[(first + stride)..]),
            MemoryMarshal.Read<uint>(values[(first + 2 * stride)..]), MemoryMarshal.Read<uint>(values[(first + 3 * stride)..])).AsByte();
    }
}
