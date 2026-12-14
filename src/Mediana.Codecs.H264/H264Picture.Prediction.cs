// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public void PredictLuma4x4(int x, int y, int mode, Span<byte> output, bool constrained = false, int plane = 0) =>
            PredictLuma(x, y, mode, output, constrained, 4, plane);

        public void PredictLuma8x8(int x, int y, int mode, Span<byte> output, bool constrained, int plane = 0)
        {
            if (output.Length != 64 || !TryWritePreparedIntra8(plane, x, y, mode, constrained, output, 8, 0))
            {
                PredictLuma(x, y, mode, output, constrained, 8, plane);
            }
        }

        private void PredictLuma(int x, int y, int mode, Span<byte> output, bool constrained, int size, int plane)
        {
            if (SampleBytes == 1)
            {
                PredictLuma<byte>(x, y, mode, output, constrained, size, plane);
            }
            else
            {
                PredictLuma<ushort>(x, y, mode, MemoryMarshal.Cast<byte, ushort>(output), constrained, size, plane);
            }
        }

        private void PredictLuma<TSample>(int x, int y, int mode, Span<TSample> output, bool constrained, int size, int plane)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            Span<TSample> top = stackalloc TSample[16];
            Span<TSample> left = stackalloc TSample[8];
            (bool hasTop, bool hasLeft, TSample? corner) = ReadLumaNeighbours(x, y, size, top, left, constrained, plane, mode);
            if (size == 8)
            {
                H264IntraPrediction<TSample>.Luma8x8(mode, hasTop ? top : [], hasLeft ? left : [], corner, output, MaximumSample);
            }
            else
            {
                H264IntraPrediction<TSample>.Luma4x4(mode, hasTop ? top[..8] : [], hasLeft ? left[..4] : [], corner, output, MaximumSample);
            }
        }

        public void ReconstructSimpleIntra8x8(int plane, int x, int y, int mode, bool constrained, int delta, bool uncoded)
        {
            (int offset, int stride) = SampleLocation(plane, x, y);
            Span<byte> pixels = Plane(plane)[(offset * SampleBytes)..];
            if (SampleBytes == 1)
            {
                if (!TryWritePreparedIntra8(plane, x, y, mode, constrained, pixels, stride, delta))
                {
                    ReconstructSimpleIntra8x8<byte>(plane, x, y, mode, constrained, delta, pixels, stride);
                }
            }
            else
            {
                ReconstructSimpleIntra8x8<ushort>(plane, x, y, mode, constrained, delta,
                    MemoryMarshal.Cast<byte, ushort>(pixels), stride);
            }
            if (uncoded)
            {
                ClearBlockCounts(plane, x, y, 8, 8);
            }
            MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, 2);
        }

        private bool TryWritePreparedIntra8(int plane, int x, int y, int mode, bool constrained,
            Span<byte> output, int outputStride, int delta)
        {
            if (!H264SampleAverage.SupportsByteShuffle || SampleBytes != 1 || Layout.MacroblockAdaptiveFrameField ||
                (plane != 0 && !FullResolutionChroma) || (uint)mode > 2 || ((x | y) & 7) != 0)
            {
                return false;
            }

            bool hasTop = mode != 1 && IsAvailable(x, y - 1, constrained);
            bool hasLeft = mode != 0 && IsAvailable(x - 1, y, constrained);
            if (hasTop && !IsAvailable(x + 4, y - 1, constrained))
            {
                return false;
            }
            if (!H264IntraPrediction.IsLumaModeAvailable(mode, hasTop, hasLeft, false))
            {
                throw new InvalidDataException("An H.264 intra prediction references unavailable neighbours.");
            }

            int stride = Width;
            ReadOnlySpan<byte> pixels = Plane(plane);
            int start = y * stride + x;
            ReadOnlySpan<byte> top = hasTop
                ? pixels.Slice(start - stride, IsAvailable(x + 8, y - 1, constrained) ? 9 : 8) : [];
            Span<byte> left = stackalloc byte[8];
            if (hasLeft)
            {
                for (int row = 0; row < left.Length; row++)
                {
                    left[row] = pixels[start - 1 + row * stride];
                }
            }
            byte? corner = IsAvailable(x - 1, y - 1, constrained) ? pixels[start - stride - 1] : null;
            H264PackedSimpleIntra8.Write(mode, top, hasLeft ? left : [], corner, output, outputStride, delta);
            return true;
        }

        private void ReconstructSimpleIntra8x8<TSample>(int plane, int x, int y, int mode, bool constrained,
            int delta, Span<TSample> pixels, int stride) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            Span<TSample> top = stackalloc TSample[16];
            Span<TSample> left = stackalloc TSample[8];
            (bool hasTop, bool hasLeft, TSample? corner) = ReadLumaNeighbours(x, y, 8, top, left, constrained, plane, mode);
            H264IntraPrediction<TSample>.WriteSimple8x8(mode, hasTop ? top : [], hasLeft ? left : [], corner,
                pixels, stride, MaximumSample, delta);
        }

        public (bool HasTop, bool HasLeft, byte? Corner) ReadLumaNeighbours(int x, int y, int size,
            Span<byte> top, Span<byte> left, bool constrained = false) =>
            ReadLumaNeighbours<byte>(x, y, size, top, left, constrained);

        private (bool HasTop, bool HasLeft, TSample? Corner) ReadLumaNeighbours<TSample>(int x, int y, int size,
            Span<TSample> top, Span<TSample> left, bool constrained, int plane = 0, int? mode = null)
            where TSample : unmanaged
        {
            if (Layout.MacroblockAdaptiveFrameField)
            {
                bool needCorner = size == 8 || mode is null or 4 or 5 or 6;
                int length = size == 8 || mode is null or 3 or 7 ? size * 2 : size;
                return ReadMappedNeighbours(plane, x, y, size, size, length, mode is 1 or 8 ? [] : top,
                    mode is 0 or 3 or 7 ? [] : left, constrained, needCorner);
            }
            Span<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(plane));
            bool allowSwitchingIntra = constrained && HasSwitchingIntra && IsSwitchingIntra(Grid.Address(x, y));
            bool hasTop = IsAvailable(x, y - 1, constrained, allowSwitchingIntra);
            bool hasLeft = IsAvailable(x - 1, y, constrained, allowSwitchingIntra);
            if (hasTop)
            {
                int length = size * 2;
                int topRow = (y - 1) * Width + x;
                // Reconstruction and intra availability are stored per 4x4 block.
                for (int index = 0; index < length;)
                {
                    int count = Math.Min(4 - ((x + index) & 3), length - index);
                    Span<TSample> group = top.Slice(index, count);
                    if (index == 0 || IsAvailable(x + index, y - 1, constrained, allowSwitchingIntra))
                    {
                        pixels.Slice(topRow + index, count).CopyTo(group);
                    }
                    else
                    {
                        group.Fill(top[size - 1]);
                    }
                    index += count;
                }
            }
            if (hasLeft)
            {
                for (int index = 0; index < size; index++)
                {
                    left[index] = pixels[(y + index) * Width + x - 1];
                }
            }
            TSample? corner = IsAvailable(x - 1, y - 1, constrained, allowSwitchingIntra) ? pixels[(y - 1) * Width + x - 1] : null;
            return (hasTop, hasLeft, corner);
        }

        public void PredictMacroblock(int plane, int x, int y, int mode, Span<byte> output, bool constrained = false)
        {
            if (SampleBytes == 1)
            {
                PredictMacroblock<byte>(plane, x, y, mode, output, constrained);
            }
            else
            {
                PredictMacroblock<ushort>(plane, x, y, mode, MemoryMarshal.Cast<byte, ushort>(output), constrained);
            }
        }

        public void PredictChromaMacroblock(int x, int y, int mode, Span<byte> output, bool constrained = false)
        {
            int planeBytes = ChromaMacroblockBytes;
            if (Layout.MacroblockAdaptiveFrameField && HasSubsampledChroma && mode == 0)
            {
                if (SampleBytes == 1)
                {
                    PredictMappedChromaDc(1, 2, x, y, output, ChromaMacroblockHeight, constrained);
                }
                else
                {
                    PredictMappedChromaDc(1, 2, x, y, MemoryMarshal.Cast<byte, ushort>(output), ChromaMacroblockHeight, constrained);
                }
                return;
            }
            if (Layout.MacroblockAdaptiveFrameField || FullResolutionChroma)
            {
                PredictMacroblock(1, x, y, mode, output[..planeBytes], constrained);
                PredictMacroblock(2, x, y, mode, output[planeBytes..], constrained);
                return;
            }

            int lumaX = x * ChromaHorizontalScale;
            int lumaY = y * ChromaVerticalScale;
            bool allowSwitchingIntra = constrained && HasSwitchingIntra && IsSwitchingIntra(Grid.Address(lumaX, lumaY));
            bool hasTop = mode != 1 && IsAvailable(lumaX, lumaY - 1, constrained, allowSwitchingIntra);
            bool hasLeft = mode != 2 && IsAvailable(lumaX - 1, lumaY, constrained, allowSwitchingIntra);
            bool hasCorner = mode == 3 && IsAvailable(lumaX - 1, lumaY - 1, constrained, allowSwitchingIntra);
            if (SampleBytes == 1)
            {
                PredictRasterChromaMacroblock<byte>(x, y, mode, output, hasTop, hasLeft, hasCorner);
            }
            else
            {
                PredictRasterChromaMacroblock<ushort>(x, y, mode, MemoryMarshal.Cast<byte, ushort>(output),
                    hasTop, hasLeft, hasCorner);
            }
        }

        private void PredictRasterChromaMacroblock<TSample>(int x, int y, int mode, Span<TSample> output,
            bool hasTop, bool hasLeft, bool hasCorner) where TSample : unmanaged, IBinaryInteger<TSample>
        {
            const int size = 8;
            int height = ChromaMacroblockHeight;
            int stride = Stride(1);
            Span<TSample> top = stackalloc TSample[size];
            Span<TSample> left = stackalloc TSample[height];
            for (int plane = 1; plane <= 2; plane++)
            {
                ReadOnlySpan<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(plane));
                TSample? corner = ReadRasterMacroblockNeighbours(pixels, stride, x, y, size, height, top, left,
                    hasTop, hasLeft, hasCorner);
                H264IntraPrediction<TSample>.Chroma(mode, hasTop ? top : [], hasLeft ? left : [], corner,
                    output.Slice((plane - 1) * ChromaMacroblockSamples, ChromaMacroblockSamples), height, MaximumSample);
            }
        }

        public Span<byte> PredictIntra16InPlace(int plane, int x, int y, int mode, bool constrained, out int stride)
        {
            (int offset, int sampleStride) = SampleLocation(plane, x, y);
            Span<byte> output = Plane(plane)[(offset * SampleBytes)..];
            if (SampleBytes == 1)
            {
                PredictMacroblock<byte>(plane, x, y, mode, output, constrained, sampleStride);
            }
            else
            {
                PredictMacroblock<ushort>(plane, x, y, mode, MemoryMarshal.Cast<byte, ushort>(output), constrained, sampleStride);
            }
            stride = sampleStride;
            return output;
        }

        public void FinishIntra16(int plane, int x, int y, bool clearCounts)
        {
            if (clearCounts)
            {
                ClearBlockCounts(plane, x, y, 16, 16);
            }
            MarkReconstructed(BlockIndex(plane, x, y), Stride(plane) / 4, 4);
        }

        internal bool TryReadLuma16Neighbours(int x, int y, Span<byte> top, Span<byte> left, out byte corner)
        {
            (bool hasTop, bool hasLeft, byte? topLeft) = ReadMacroblockNeighbours(0, x, y, 16, 16, top, left, false);
            corner = topLeft.GetValueOrDefault();
            return hasTop && hasLeft && topLeft.HasValue;
        }

        internal bool TryReadChroma8Neighbours(int x, int y, Span<byte> top, Span<byte> left,
            out byte cbCorner, out byte crCorner)
        {
            cbCorner = 0;
            crCorner = 0;
            if (Sequence.ChromaFormat != 1 || SampleBytes != 1 || Layout.MacroblockAdaptiveFrameField ||
                !IsAvailable(x, y - 1, constrained: false) || !IsAvailable(x - 1, y, constrained: false) ||
                !IsAvailable(x - 1, y - 1, constrained: false))
            {
                return false;
            }

            int stride = Stride(1);
            cbCorner = ReadRasterMacroblockNeighbours(ReadPlane(1), stride, x / 2, y / 2,
                8, 8, top[..8], left[..8], true, true, true).GetValueOrDefault();
            crCorner = ReadRasterMacroblockNeighbours(ReadPlane(2), stride, x / 2, y / 2,
                8, 8, top[8..], left[8..], true, true, true).GetValueOrDefault();
            return true;
        }

        private void PredictMacroblock<TSample>(int plane, int x, int y, int mode, Span<TSample> output, bool constrained, int lumaStride = 16)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int size = 16 / HorizontalScale(plane);
            int height = 16 / VerticalScale(plane);
            if (plane != 0 && !FullResolutionChroma && Layout.MacroblockAdaptiveFrameField && mode == 0)
            {
                PredictMappedChromaDc(plane, 1, x, y, output, height, constrained);
                return;
            }
            Span<TSample> top = stackalloc TSample[16];
            Span<TSample> left = stackalloc TSample[16];
            (bool hasTop, bool hasLeft, TSample? corner) = ReadMacroblockNeighbours(plane, x, y, size, height, top, left, constrained, mode);
            if (plane == 0 || FullResolutionChroma)
            {
                H264IntraPrediction<TSample>.Luma16x16(mode, hasTop ? top : [], hasLeft ? left : [], corner, output, MaximumSample, lumaStride);
            }
            else
            {
                H264IntraPrediction<TSample>.Chroma(mode, hasTop ? top[..8] : [], hasLeft ? left[..height] : [], corner, output, height, MaximumSample);
            }
        }

        private (bool HasTop, bool HasLeft, TSample? Corner) ReadMacroblockNeighbours<TSample>(int plane, int x, int y,
            int size, int height, Span<TSample> top, Span<TSample> left, bool constrained, int? mode = null) where TSample : unmanaged
        {
            if (Layout.MacroblockAdaptiveFrameField)
            {
                bool luma = plane == 0 || FullResolutionChroma;
                return ReadMappedNeighbours(plane, x, y, size, height, size, mode == 1 ? [] : top,
                    mode == (luma ? 0 : 2) ? [] : left, constrained, mode is null or 3);
            }
            int stride = Stride(plane);
            Span<TSample> pixels = MemoryMarshal.Cast<byte, TSample>(Plane(plane));
            int scale = HorizontalScale(plane);
            int verticalScale = VerticalScale(plane);
            bool hasTop = IsAvailable(x * scale, y * verticalScale - 1, constrained);
            bool hasLeft = IsAvailable(x * scale - 1, y * verticalScale, constrained);
            bool hasCorner = IsAvailable(x * scale - 1, y * verticalScale - 1, constrained);
            TSample? corner = ReadRasterMacroblockNeighbours<TSample>(pixels, stride, x, y, size, height, top, left,
                hasTop, hasLeft, hasCorner);
            return (hasTop, hasLeft, corner);
        }

        private static TSample? ReadRasterMacroblockNeighbours<TSample>(ReadOnlySpan<TSample> pixels, int stride,
            int x, int y, int size, int height, Span<TSample> top, Span<TSample> left,
            bool hasTop, bool hasLeft, bool hasCorner) where TSample : unmanaged
        {
            int start = y * stride + x;
            if (hasTop)
            {
                pixels.Slice(start - stride, size).CopyTo(top);
            }
            if (hasLeft)
            {
                int offset = start - 1;
                for (int index = 0; index < height; index++, offset += stride)
                {
                    left[index] = pixels[offset];
                }
            }
            return hasCorner ? pixels[start - stride - 1] : null;
        }
    }
}
