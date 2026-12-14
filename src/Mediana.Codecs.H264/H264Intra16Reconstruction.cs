// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static class H264Intra16Reconstruction
    {
        public static void Read<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            int plane, int x, int y, int mode, int pattern, int qp, bool constrained)
            where TReader : IH264ResidualReader
        {
            Span<int> levels = stackalloc int[16];
            Span<int> dc = stackalloc int[16];
            int bitDepth = plane == 0 ? target.Sequence.LumaBitDepth : target.Sequence.ChromaBitDepth;
            bool field = target.IsFieldMacroblock(x, y);
            ReadOnlySpan<byte> scaling = target.Scaling4x4(plane, intra: true);
            int dcCount = reader.Read(ref bits, H264ResidualCategory.Intra16LumaDc, plane, x, y, levels);
            if (dcCount == 0)
            {
                dc.Clear();
            }
            else
            {
                H264InverseTransform.LumaDc(levels, qp, dc, bitDepth, field, scaling);
            }
            Span<byte> pixels = target.PredictIntra16InPlace(plane, x, y, mode, constrained, out int stride);
            if (pattern == 0)
            {
                if (dcCount != 0)
                {
                    AddDc(pixels, stride, target.SampleBytes, target.MaximumSample, dc);
                }
            }
            else
            {
                ReadBlocks(ref bits, reader, target, plane, x, y, pattern, qp, bitDepth, field, pixels, stride, levels[..15], dc, scaling);
            }
            target.FinishIntra16(plane, x, y, pattern == 0);
        }

        private static void ReadBlocks<TReader>(ref H264BitReader bits, TReader reader, H264Picture target,
            int plane, int x, int y, int pattern, int qp, int bitDepth, bool field, scoped Span<byte> pixels,
            int stride, scoped Span<int> levels, scoped ReadOnlySpan<int> dc, scoped ReadOnlySpan<byte> scaling)
            where TReader : IH264ResidualReader
        {
            Span<byte> counts = target.HasPackedResiduals ? [] : target.Counts(plane);
            int countStride = counts.IsEmpty ? 0 : target.Stride(plane) / 4;
            int start = counts.IsEmpty ? 0 : target.BlockIndex(plane, x, y);
            int sampleBytes = target.SampleBytes;
            Span<int> residual = stackalloc int[16];
            for (int index = 0; index < 16; index++)
            {
                (int blockX, int blockY) = H264Picture.LumaBlockPosition(index);
                bool coded = (pattern & (1 << (index / 4))) != 0;
                int count = 0;
                if (coded)
                {
                    count = reader.Read(ref bits, H264ResidualCategory.Intra16LumaAc, plane, x + blockX, y + blockY, levels);
                }
                else
                {
                    levels.Clear();
                }
                if (!counts.IsEmpty)
                {
                    counts[start + blockY / 4 * countStride + blockX / 4] = (byte)count;
                }
                int scaledDc = dc[blockY + blockX / 4];
                if (count == 0 && scaledDc == 0)
                {
                    continue;
                }
                Span<byte> block = pixels[((blockY * stride + blockX) * sampleBytes)..];
                if (scaling.IsEmpty && Vector128.IsHardwareAccelerated &&
                    H264InverseTransform.TryReconstruct4x4(levels, qp, scaledDc, block, stride, block, stride,
                        maximum: target.MaximumSample, field: field))
                {
                    continue;
                }
                H264InverseTransform.Residual4x4(levels, qp, residual, scaledDc, bitDepth, field, scaling);
                if (sampleBytes == 1)
                {
                    H264SampleReconstruction.Write(block, stride, residual, 4, block, stride);
                }
                else
                {
                    Span<ushort> samples = MemoryMarshal.Cast<byte, ushort>(block);
                    H264HighPrecisionReconstruction.Write(samples, stride, residual, 4, samples, stride, target.MaximumSample);
                }
            }
        }

        private static void AddDc(Span<byte> pixels, int stride, int sampleBytes, int maximum, ReadOnlySpan<int> dc)
        {
            if (sampleBytes != 1)
            {
                AddHighPrecisionDc(MemoryMarshal.Cast<byte, ushort>(pixels), stride, maximum, dc);
                return;
            }
            if (!Vector128.IsHardwareAccelerated)
            {
                AddDcScalar(pixels, stride, maximum, dc);
                return;
            }
            WriteDcRows(pixels, stride, pixels, stride, dc, inPlace: true);
        }

        internal static void WriteDcRows(ReadOnlySpan<byte> predictor, int predictorStride, Span<byte> pixels,
            int stride, ReadOnlySpan<int> dc, bool inPlace)
        {
            for (int row = 0; row < 16; row += 4)
            {
                int d0 = RoundDc(dc[row]);
                int d1 = RoundDc(dc[row + 1]);
                int d2 = RoundDc(dc[row + 2]);
                int d3 = RoundDc(dc[row + 3]);
                if ((d0 | d1 | d2 | d3) == 0)
                {
                    if (!inPlace)
                    {
                        H264BlockRows.Copy(predictor[(row * predictorStride)..], predictorStride,
                            pixels[(row * stride)..], stride, 16, 4);
                    }
                    continue;
                }
                Vector128<byte> add = Vector128.Create(Repeat(d0), Repeat(d1), Repeat(d2), Repeat(d3)).AsByte();
                Vector128<byte> subtract = Vector128.Create(Repeat(-d0), Repeat(-d1), Repeat(-d2), Repeat(-d3)).AsByte();
                for (int line = row; line < row + 4; line++)
                {
                    Span<byte> destination = pixels[(line * stride)..];
                    Vector128<byte> prediction = MemoryMarshal.Read<Vector128<byte>>(predictor[(line * predictorStride)..]);
                    Vector128<byte> result = Vector128.AddSaturate(Vector128.SubtractSaturate(prediction, subtract), add);
                    MemoryMarshal.Write(destination, in result);
                }
            }
        }

        internal static void AddHighPrecisionDc(Span<ushort> pixels, int stride, int maximum, ReadOnlySpan<int> dc)
        {
            if (!Vector128.IsHardwareAccelerated)
            {
                AddDcScalar(pixels, stride, maximum, dc);
                return;
            }

            for (int row = 0; row < 16; row += 4)
            {
                int d0 = RoundDc(dc[row]);
                int d1 = RoundDc(dc[row + 1]);
                int d2 = RoundDc(dc[row + 2]);
                int d3 = RoundDc(dc[row + 3]);
                if ((d0 | d1 | d2 | d3) == 0)
                {
                    continue;
                }

                Vector128<short> left = Vector128.Create(RepeatHigh(d0), RepeatHigh(d1));
                Vector128<short> right = Vector128.Create(RepeatHigh(d2), RepeatHigh(d3));
                for (int line = row; line < row + 4; line++)
                {
                    Span<ushort> samples = pixels.Slice(line * stride, 16);
                    Vector128<short> a = Vector128.Create<ushort>(samples).AsInt16();
                    Vector128<short> b = Vector128.Create<ushort>(samples[8..]).AsInt16();
                    H264HighPrecisionReconstruction.AddClipped(a, left, maximum).AsUInt16().CopyTo(samples);
                    H264HighPrecisionReconstruction.AddClipped(b, right, maximum).AsUInt16().CopyTo(samples[8..]);
                }
            }
        }

        private static Vector64<short> RepeatHigh(int delta) => Vector64.Create(short.CreateSaturating(delta));

        private static void AddDcScalar<TSample>(Span<TSample> pixels, int stride, int maximum, ReadOnlySpan<int> dc)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            for (int row = 0; row < 16; row++)
            {
                for (int column = 0; column < 16; column++)
                {
                    int index = row * stride + column;
                    int delta = RoundDc(dc[row / 4 * 4 + column / 4]);
                    int predicted = int.CreateTruncating(pixels[index]);
                    pixels[index] = TSample.CreateTruncating(Math.Clamp(predicted + delta, 0, maximum));
                }
            }
        }

        private static int RoundDc(int scaledDc) => (int)(((long)scaledDc + 32) >> 6);
        private static uint Repeat(int delta) => (uint)Math.Clamp(delta, 0, byte.MaxValue) * 0x01010101u;
    }
}
