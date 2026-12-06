// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcProgressiveInterLuma
    {
        private const int LumaSize = 16;
        private const int BlockSize = 4;
        private const int GroupSize = 8;
        internal static void Read(ref H264BitReader bits, H264Picture target, int x, int y, int pattern,
            int qp, int maximumPrefix, scoped ReadOnlySpan<byte> prediction)
        {
            int stride = target.Width;
            int blockStride = stride / BlockSize;
            int firstBlock = (y / BlockSize) * blockStride + x / BlockSize;
            Span<byte> pixels = target.Plane(0)[(y * stride + x)..];
            Span<byte> counts = target.Counts(0);
            Span<byte> modes = target.Modes[firstBlock..];
            bool leftAvailable = target.IsInCurrentSlice(x - 1, y);
            bool topAvailable = target.IsInCurrentSlice(x, y - 1);
            Span<int> coefficients = stackalloc int[32];
            for (int group = 0; group < 4; group++)
            {
                int groupX = (group & 1) * GroupSize;
                int groupY = (group >> 1) * GroupSize;
                if ((pattern & (1 << group)) == 0)
                {
                    int first = firstBlock + groupY / BlockSize * blockStride + groupX / BlockSize;
                    counts.Slice(first, 2).Clear();
                    counts.Slice(first + blockStride, 2).Clear();
                    H264BlockRows.Copy(prediction[(groupY * LumaSize + groupX)..], LumaSize,
                        pixels[(groupY * stride + groupX)..], stride, GroupSize, GroupSize);
                    continue;
                }
                for (int row = 0; row < 2; row++)
                {
                    int blockY = groupY + row * BlockSize;
                    int block = firstBlock + blockY / BlockSize * blockStride + groupX / BlockSize;
                    bool top = topAvailable || blockY != 0;
                    int leftCount = ReadCount(ref bits, counts, block, blockStride, leftAvailable || groupX != 0, top,
                        coefficients[..16], maximumPrefix);
                    int rightCount = ReadCount(ref bits, counts, block + 1, blockStride, true, top,
                        coefficients[16..], maximumPrefix);
                    Span<byte> output = pixels[(blockY * stride + groupX)..];
                    ReadOnlySpan<byte> predicted = prediction[(blockY * LumaSize + groupX)..];
                    if (leftCount > 1 && rightCount > 1 &&
                        ((Avx2.IsSupported && H264InverseTransform.TryReconstructFramePair(coefficients, qp, predicted, LumaSize, output, stride)) ||
                        (Sse41.IsSupported && H264InverseTransform.TryReconstructNarrowFramePair(coefficients, qp, predicted, LumaSize, output, stride))))
                    {
                        continue;
                    }
                    WriteBlock(target, x + groupX, y + blockY, qp, predicted, output, stride, coefficients[..16], leftCount);
                    WriteBlock(target, x + groupX + BlockSize, y + blockY, qp, predicted[BlockSize..], output[BlockSize..],
                        stride, coefficients[16..], rightCount);
                }
            }
            for (int row = 0; row < LumaSize / BlockSize; row++)
            {
                Span<byte> cells = modes[(row * blockStride)..];
                uint ready = BinaryPrimitives.ReadUInt32LittleEndian(cells) & 0x7f7f7f7fu;
                BinaryPrimitives.WriteUInt32LittleEndian(cells, ready);
            }
        }

        private static int ReadCount(ref H264BitReader bits, Span<byte> counts, int block, int stride,
            bool left, bool top, scoped Span<int> levels, int maximumPrefix)
        {
            int neighbour = H264CavlcResidualReader.NeighbourCount(counts, block, stride, left, top);
            int count = H264Cavlc.Read(ref bits, levels, neighbour, maximumPrefix);
            counts[block] = (byte)count;
            return count;
        }

        private static void WriteBlock(H264Picture target, int x, int y, int qp, ReadOnlySpan<byte> prediction,
            Span<byte> pixels, int stride, ReadOnlySpan<int> coefficients, int count)
        {
            if (count == 0)
            {
                H264BlockRows.Copy(prediction, LumaSize, pixels, stride, BlockSize, BlockSize);
            }
            else if (!H264InverseTransform.TryReconstructFrame4x4(coefficients, qp, null, prediction, LumaSize, pixels, stride, hasAc: count > 1))
            {
                target.Reconstruct4x4(0, x, y, prediction, LumaSize, coefficients, qp);
            }
        }
    }
}
