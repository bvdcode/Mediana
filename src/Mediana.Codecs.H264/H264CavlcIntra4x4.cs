// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264CavlcIntra4x4
    {
        private const int BlockSize = 4;
        private const int Samples = BlockSize * BlockSize;

        internal static void Read(ref H264BitReader bits, H264Picture picture, int x, int y, int pattern, int qp,
            bool constrained, int maximumPrefix)
        {
            int stride = picture.Width;
            int blockStride = stride / BlockSize;
            Span<byte> pixels = picture.Plane(0);
            Span<byte> modes = picture.Modes;
            Span<byte> counts = picture.Counts(0);
            Span<byte> predicted = stackalloc byte[Samples];
            Span<int> coefficients = stackalloc int[Samples];
            bool leftInSlice = picture.IsInCurrentSlice(x - 1, y);
            bool topInSlice = picture.IsInCurrentSlice(x, y - 1);
            for (int index = 0; index < 16; index++)
            {
                (int shiftX, int shiftY) = H264Picture.LumaBlockPosition(index);
                int column = x + shiftX;
                int row = y + shiftY;
                int position = row / BlockSize * blockStride + column / BlockSize;
                bool left = shiftX != 0 || leftInSlice;
                bool top = shiftY != 0 || topInSlice;
                int count = 0;
                if ((pattern & (1 << (index / 4))) != 0)
                {
                    int neighbour = H264CavlcResidualReader.NeighbourCount(counts, position, blockStride, left, top);
                    count = H264Cavlc.Read(ref bits, coefficients, neighbour, maximumPrefix);
                }
                counts[position] = (byte)count;
                int pixel = row * stride + column;
                int mode = modes[position] & 127;
                Predict(picture, pixels, modes, column, row, position, pixel, stride, blockStride, mode,
                    constrained, left, top, predicted);
                Span<byte> output = pixels[pixel..];
                if (count == 0)
                {
                    H264BlockRows.Copy(predicted, BlockSize, output, stride, BlockSize, BlockSize);
                }
                else if (!H264InverseTransform.TryReconstructFrame4x4(coefficients, qp, null, predicted, BlockSize, output, stride, hasAc: count > 1))
                {
                    picture.Reconstruct4x4(0, column, row, predicted, BlockSize, coefficients, qp);
                }
                modes[position] &= 127;
            }
        }

        private static void Predict(H264Picture picture, ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> modes,
            int x, int y, int block, int pixel, int stride, int blockStride, int mode,
            bool constrained, bool leftInSlice, bool topInSlice, Span<byte> output)
        {
            scoped ReadOnlySpan<byte> top = [];
            scoped ReadOnlySpan<byte> left = [];
            Span<byte> topWithEdge = stackalloc byte[8];
            Span<byte> leftStorage = stackalloc byte[4];
            if (mode is not (1 or 8) && topInSlice && IsAvailable(modes[block - blockStride], constrained))
            {
                int start = pixel - stride;
                if (mode <= 2)
                {
                    top = pixels.Slice(start, BlockSize);
                }
                else if (picture.IsInCurrentSlice(x + BlockSize, y - 1) && IsAvailable(modes[block + 1 - blockStride], constrained))
                {
                    top = pixels.Slice(start, 2 * BlockSize);
                }
                else
                {
                    pixels.Slice(start, BlockSize).CopyTo(topWithEdge);
                    topWithEdge[BlockSize..].Fill(topWithEdge[BlockSize - 1]);
                    top = topWithEdge;
                }
            }
            if (mode is not (0 or 3 or 7) && leftInSlice && IsAvailable(modes[block - 1], constrained))
            {
                for (int row = 0; row < BlockSize; row++)
                {
                    leftStorage[row] = pixels[pixel - 1 + row * stride];
                }
                left = leftStorage;
            }
            byte? corner = null;
            if (mode is 4 or 5 or 6 && picture.IsInCurrentSlice(x - 1, y - 1) &&
                IsAvailable(modes[block - blockStride - 1], constrained))
            {
                corner = pixels[pixel - stride - 1];
            }
            H264IntraPrediction.Luma4x4(mode, top, left, corner, output);
        }

        private static bool IsAvailable(byte mode, bool constrained) =>
            mode < 128 && (!constrained || mode != H264Picture.InterMode);
    }
}
