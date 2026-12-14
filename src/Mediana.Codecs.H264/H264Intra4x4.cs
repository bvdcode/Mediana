// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264Intra4x4<TSample> where TSample : unmanaged, IBinaryInteger<TSample>
    {
        private const int BlockSize = 4;
        private const int Samples = BlockSize * BlockSize;

        internal static void Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture picture, int plane,
            int x, int y, int pattern, int qp, bool constrained) where TReader : IH264ResidualReader
        {
            int blockStride = picture.Width / BlockSize;
            int firstBlock = picture.BlockIndex(plane, x, y);
            (int origin, int stride) = picture.SampleLocation(plane, x, y);
            Span<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(picture.Plane(plane));
            Span<byte> modes = picture.Modes;
            Span<byte> counts = picture.HasPackedResiduals ? [] : picture.Counts(plane);
            Span<TSample> predicted = stackalloc TSample[Samples];
            Span<int> coefficients = stackalloc int[Samples];
            int rowBytes = BlockSize * picture.SampleBytes;
            ReadOnlySpan<byte> scaling = picture.Scaling4x4(plane, intra: true);
            bool adaptive = picture.Layout.MacroblockAdaptiveFrameField;
            bool field = picture.IsFieldMacroblock(x, y);
            bool leftInSlice = !adaptive && picture.IsInCurrentSlice(x - 1, y);
            bool topInSlice = !adaptive && picture.IsInCurrentSlice(x, y - 1);
            bool switching = constrained && picture.HasSwitchingIntra;
            int maximumPrefix = reader is H264CavlcResidualReader cavlc ? cavlc.MaximumPrefix(plane) : 0;
            for (int index = 0; index < 16; index++)
            {
                (int shiftX, int shiftY) = H264Picture.LumaBlockPosition(index);
                int column = x + shiftX;
                int row = y + shiftY;
                int position = firstBlock + shiftY / BlockSize * blockStride + shiftX / BlockSize;
                bool left = shiftX != 0 || leftInSlice;
                bool top = shiftY != 0 || topInSlice;
                int count = 0;
                if ((pattern & (1 << (index / 4))) != 0)
                {
                    if (typeof(TReader) == typeof(H264CavlcResidualReader) && !adaptive)
                    {
                        int neighbour = H264CavlcResidualReader.NeighbourCount(counts, position, blockStride, left, top);
                        count = H264Cavlc.Read(ref bits, coefficients, neighbour, maximumPrefix);
                    }
                    else
                    {
                        count = reader.Read(ref bits, H264ResidualCategory.Luma4x4, plane, column, row, coefficients);
                    }
                }
                if (!counts.IsEmpty)
                {
                    counts[position] = (byte)count;
                }
                int pixel = origin + shiftY * stride + shiftX;
                int mode = modes[position] & 127;
                if (switching || (adaptive && (shiftX == 0 || shiftY == 0)))
                {
                    picture.PredictLuma4x4(column, row, mode, MemoryMarshal.AsBytes(predicted), constrained, plane);
                }
                else
                {
                    Predict(picture, pixels, modes, column, row, position, pixel, stride, blockStride, mode,
                        constrained, left, top, predicted);
                }
                Span<byte> output = MemoryMarshal.AsBytes(pixels[pixel..]);
                ReadOnlySpan<byte> prediction = MemoryMarshal.AsBytes(predicted);
                if (count == 0)
                {
                    H264BlockRows.Copy(prediction, rowBytes, output, stride * picture.SampleBytes, rowBytes, BlockSize);
                }
                else if (!Vector128.IsHardwareAccelerated || !scaling.IsEmpty ||
                    !H264InverseTransform.TryReconstruct4x4(coefficients, qp, null, prediction, BlockSize, output,
                        stride, hasAc: count > 1, maximum: picture.MaximumSample, field: field))
                {
                    picture.Reconstruct4x4(plane, column, row, prediction, BlockSize, coefficients, qp, field: field, scaling: scaling);
                }
                modes[position] = (byte)mode;
            }
        }

        private static void Predict(H264Picture picture, ReadOnlySpan<TSample> pixels, ReadOnlySpan<byte> modes,
            int x, int y, int block, int pixel, int stride, int blockStride, int mode,
            bool constrained, bool leftInSlice, bool topInSlice, Span<TSample> output)
        {
            scoped ReadOnlySpan<TSample> top = [];
            scoped ReadOnlySpan<TSample> left = [];
            Span<TSample> topWithEdge = stackalloc TSample[8];
            Span<TSample> leftStorage = stackalloc TSample[4];
            if (mode is not (1 or 8) && topInSlice && IsAvailable(modes[block - blockStride], constrained))
            {
                int start = pixel - stride;
                if (mode <= 2)
                {
                    top = pixels.Slice(start, BlockSize);
                }
                else if (HasTopRight(picture, x, y) && IsAvailable(modes[block + 1 - blockStride], constrained))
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
            TSample? corner = null;
            if (mode is 4 or 5 or 6 && HasCorner(picture, x, y) &&
                IsAvailable(modes[block - blockStride - 1], constrained))
            {
                corner = pixels[pixel - stride - 1];
            }
            H264IntraPrediction<TSample>.Luma4x4(mode, top, left, corner, output, picture.MaximumSample);
        }

        private static bool HasCorner(H264Picture picture, int x, int y) =>
            ((x & 15) != 0 && (y & 15) != 0) || picture.IsInCurrentSlice(x - 1, y - 1);

        // Below the first row, the next macroblock on the right has not been decoded.
        private static bool HasTopRight(H264Picture picture, int x, int y) =>
            (y & 15) == 0 ? picture.IsInCurrentSlice(x + BlockSize, y - 1) : (x & 15) < 16 - BlockSize;

        private static bool IsAvailable(byte mode, bool constrained) =>
            mode < 128 && (!constrained || mode != H264Picture.InterMode);
    }
}
