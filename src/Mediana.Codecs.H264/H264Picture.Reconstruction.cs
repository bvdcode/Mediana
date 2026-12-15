// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public void WriteStationarySkip(H264Picture reference, int x, int y, int blocks = 1)
        {
            MarkStationarySkip(x, y, blocks, 0, -1);
            CopyAlignedBlocks(reference, x, y, blocks);
        }

        internal void CopyAlignedBlocks(H264Picture reference, int x, int y, int blocks)
        {
            H264MacroblockRows rows = H264MacroblockRows.At(this, x, y);
            int bytes = blocks * 16 * SampleBytes;
            H264BlockRows.Copy(reference.ReadPlane(0)[rows.Luma..], rows.LumaStride, Plane(0)[rows.Luma..],
                rows.LumaStride, bytes, 16);
            if (HasChroma)
            {
                bytes /= ChromaHorizontalScale;
                for (int plane = 1; plane <= 2; plane++)
                {
                    H264BlockRows.Copy(reference.ReadPlane(plane)[rows.Chroma..], rows.ChromaStride, Plane(plane)[rows.Chroma..],
                        rows.ChromaStride, bytes, ChromaMacroblockHeight);
                }
            }
        }

        public void MarkStationarySkip(int x, int y, int blocks, int reference0, int reference1)
        {
            // Unvisited macroblocks have zero coefficients and vectors, with both reference indices unavailable.
            MacroblockFlags.Slice(Grid.Address(x, y), blocks).Fill(H264MacroblockFlags.StationarySkip);
            Span<byte> modes = Modes;
            Span<byte> past = reference0 >= 0 ? ReferenceIndices(H264ReferenceList.L0) : [];
            Span<byte> future = reference1 >= 0 ? ReferenceIndices(H264ReferenceList.L1) : [];
            int start = BlockIndex(0, x, y);
            int stride = Width / 4;
            int count = 4 * blocks;
            for (int row = 0; row < 4; row++, start += stride)
            {
                modes.Slice(start, count).Fill(InterMode);
                if (!past.IsEmpty) { past.Slice(start, count).Fill((byte)reference0); }
                if (!future.IsEmpty) { future.Slice(start, count).Fill((byte)reference1); }
            }
        }

        internal void WriteIntra16DcOnly(int x, int y, ReadOnlySpan<byte> prediction, ReadOnlySpan<int> dc)
        {
            (int offset, int stride) = SampleLocation(0, x, y);
            Span<byte> pixels = Plane(0)[offset..];
            if (dc.IsEmpty)
            {
                H264BlockRows.Copy(prediction, 16, pixels, stride, 16, 16);
            }
            else
            {
                H264Intra16Reconstruction.WriteDcRows(prediction, 16, pixels, stride, dc, inPlace: false);
            }

            Span<byte> modes = Modes;
            Span<byte> counts = Counts(0);
            int start = BlockIndex(0, x, y);
            int blocksPerRow = Width / 4;
            for (int row = 0; row < 4; row++)
            {
                modes.Slice(start + row * blocksPerRow, 4).Fill(2);
                counts.Slice(start + row * blocksPerRow, 4).Clear();
            }
        }

        public void WriteInterPrediction(int x, int y, ReadOnlySpan<byte> prediction)
        {
            H264MacroblockRows rows = H264MacroblockRows.At(this, x, y);
            int bytes = 16 * SampleBytes;
            H264BlockRows.Copy(prediction, bytes, Plane(0)[rows.Luma..], rows.LumaStride, bytes, 16);
            ClearBlockCounts(0, x, y, 16, 16);
            if (HasChroma)
            {
                int width = 16 / ChromaHorizontalScale;
                bytes = width * SampleBytes;
                int offset = LumaMacroblockBytes;
                for (int plane = 1; plane <= 2; plane++)
                {
                    H264BlockRows.Copy(prediction[offset..], bytes, Plane(plane)[rows.Chroma..],
                        rows.ChromaStride, bytes, ChromaMacroblockHeight);
                    ClearBlockCounts(plane, x / ChromaHorizontalScale, y / ChromaVerticalScale, width, ChromaMacroblockHeight);
                    offset += ChromaMacroblockBytes;
                }
            }
            MarkReconstructed(BlockIndex(0, x, y), Width / 4, 4);
        }

        public void WriteZeroResidualBlock(int plane, int x, int y, int size, ReadOnlySpan<byte> prediction, int predictionStride)
        {
            WritePredictionPlane(plane, x, y, size, size, prediction, predictionStride);
            if (plane == 0 || FullResolutionChroma)
            {
                MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, size / 4);
            }
        }

        public void WriteConstant8x8(int plane, int x, int y, ReadOnlySpan<byte> prediction, int predictionStride, int delta)
        {
            (int offset, int stride) = SampleLocation(plane, x, y);
            Span<byte> pixels = Plane(plane);
            int amount = Math.Abs(Math.Clamp(delta, -MaximumSample, MaximumSample));
            if (SampleBytes == 1)
            {
                Vector128<byte> change = Vector128.Create((byte)amount);
                for (int row = 0; row < 8; row += 2)
                {
                    ulong first = MemoryMarshal.Read<ulong>(prediction[(row * predictionStride)..]);
                    ulong second = MemoryMarshal.Read<ulong>(prediction[((row + 1) * predictionStride)..]);
                    Vector128<byte> samples = Vector128.Create(first, second).AsByte();
                    Vector128<byte> result = delta >= 0 ? Vector128.AddSaturate(samples, change) : Vector128.SubtractSaturate(samples, change);
                    first = result.AsUInt64().GetElement(0);
                    second = result.AsUInt64().GetElement(1);
                    MemoryMarshal.Write(pixels[(offset + row * stride)..], in first);
                    MemoryMarshal.Write(pixels[(offset + (row + 1) * stride)..], in second);
                }
            }
            else
            {
                Vector128<ushort> change = Vector128.Create((ushort)amount);
                Vector128<ushort> maximum = Vector128.Create((ushort)MaximumSample);
                for (int row = 0; row < 8; row++)
                {
                    Vector128<ushort> samples = MemoryMarshal.Read<Vector128<ushort>>(prediction[(row * predictionStride * sizeof(ushort))..]);
                    Vector128<ushort> result = delta >= 0 ? Vector128.Min(Vector128.AddSaturate(samples, change), maximum)
                        : Vector128.SubtractSaturate(samples, change);
                    MemoryMarshal.Write(pixels[((offset + row * stride) * sizeof(ushort))..], in result);
                }
            }
            if (plane == 0 || FullResolutionChroma)
            {
                MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, 2);
            }
        }

        private void WritePredictionPlane(int plane, int x, int y, int width, int height,
            ReadOnlySpan<byte> prediction, int predictionStride)
        {
            (int offset, int stride) = SampleLocation(plane, x, y);
            H264BlockRows.Copy(prediction, predictionStride * SampleBytes, Plane(plane)[(offset * SampleBytes)..],
                stride * SampleBytes, width * SampleBytes, height);
            ClearBlockCounts(plane, x, y, width, height);
        }

        private void ClearBlockCounts(int plane, int x, int y, int width, int height)
        {
            if (packedResiduals)
            {
                return;
            }
            int countStride = Stride(plane) / 4;
            int first = BlockIndex(plane, x, y);
            Span<byte> counts = Counts(plane);
            for (int row = 0; row < height / 4; row++)
            {
                counts.Slice(first + row * countStride, width / 4).Clear();
            }
        }

        private void MarkReconstructed(int first, int stride, int size)
        {
            Span<byte> modes = Modes;
            for (int row = 0; row < size; row++)
            {
                Span<byte> cells = modes.Slice(first + row * stride, size);
                if (size == sizeof(uint))
                {
                    uint ready = MemoryMarshal.Read<uint>(cells) & 0x7f7f7f7fu;
                    MemoryMarshal.Write(cells, in ready);
                }
                else
                {
                    for (int column = 0; column < cells.Length; column++)
                    {
                        cells[column] &= 127;
                    }
                }
            }
        }
    }
}
