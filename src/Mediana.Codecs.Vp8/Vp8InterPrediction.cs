// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8InterPrediction
    {
        private const int BlockSize = 4;
        private const int MacroblockSize = 16;
        private const int ChromaSize = MacroblockSize / 2;
        private const int FilterBits = 7;
        private const int Rounding = 1 << (FilterBits - 1);
        private const int MaxTaps = 6;

        private static ReadOnlySpan<short> SixTap =>
        [0,0,128,0,0,0, 0,-6,123,12,-1,0, 2,-11,108,36,-8,1, 0,-9,93,50,-6,0,
         3,-16,77,77,-16,3, 0,-6,50,93,-9,0, 1,-8,36,108,-11,2, 0,-1,12,123,-6,0];

        private static ReadOnlySpan<short> Bilinear =>
            [128, 0, 112, 16, 96, 32, 80, 48, 64, 64, 48, 80, 32, 96, 16, 112];

        internal static Vp8MotionVector Chroma(in Vp8Macroblock block, int bx, int by, int version)
        {
            int x, y;
            if (block.Mode == 4)
            {
                int first = by * 8 + bx * 2;
                x = block.Blocks[first].X + block.Blocks[first + 1].X + block.Blocks[first + 4].X + block.Blocks[first + 5].X;
                y = block.Blocks[first].Y + block.Blocks[first + 1].Y + block.Blocks[first + 4].Y + block.Blocks[first + 5].Y;
                x = (x + (x < 0 ? -4 : 4)) / 8; y = (y + (y < 0 ? -4 : 4)) / 8;
            }
            else
            {
                x = (block.Motion.X + (block.Motion.X < 0 ? -1 : 1)) / 2;
                y = (block.Motion.Y + (block.Motion.Y < 0 ? -1 : 1)) / 2;
            }
            if (version == 3) { x &= ~7; y &= ~7; }
            return new(x, y);
        }

        internal static void PredictMacroblock(ReadOnlySpan<byte> reference, Span<byte> yPlane, Span<byte> uPlane,
            Span<byte> vPlane, int stride, int height, int column, int row, in Vp8Macroblock block, int version)
        {
            int x = column * MacroblockSize;
            int y = row * MacroblockSize;
            Predict(reference[..yPlane.Length], stride, height, x, y, block.Motion, version,
                yPlane[(y * stride + x)..], MacroblockSize, stride);
            if (uPlane.IsEmpty)
            {
                return;
            }

            int chromaStride = stride / 2;
            int offset = (y / 2) * chromaStride + x / 2;
            Vp8MotionVector chroma = Chroma(block, 0, 0, version);
            Predict(reference.Slice(yPlane.Length, uPlane.Length), chromaStride, height / 2, x / 2, y / 2, chroma,
                version, uPlane[offset..], ChromaSize, chromaStride);
            Predict(reference[(yPlane.Length + uPlane.Length)..], chromaStride, height / 2, x / 2, y / 2, chroma,
                version, vPlane[offset..], ChromaSize, chromaStride);
        }

        internal static void Predict(ReadOnlySpan<byte> reference, int stride, int height, int x, int y,
            Vp8MotionVector motion, int version, Span<byte> prediction) =>
            Predict(reference, stride, height, x, y, motion, version, prediction, BlockSize, BlockSize);

        internal static void Predict(ReadOnlySpan<byte> reference, int stride, int height, int x, int y,
            Vp8MotionVector motion, int version, Span<byte> prediction, int size, int outputStride)
        {
            if (size is not (BlockSize or ChromaSize or MacroblockSize))
            {
                throw new ArgumentOutOfRangeException(nameof(size));
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(outputStride, size);
            x += motion.X >> 3;
            y += motion.Y >> 3;
            int xPhase = motion.X & 7;
            int yPhase = motion.Y & 7;
            if ((xPhase | yPhase) == 0 && x >= 0 && x <= stride - size && y >= 0 && y <= height - size)
            {
                int origin = y * stride + x;
                for (int row = 0; row < size; row++)
                {
                    reference.Slice(origin + row * stride, size).CopyTo(prediction.Slice(row * outputStride, size));
                }
                return;
            }
            bool bilinear = version != 0;
            ReadOnlySpan<short> horizontal = GetCoefficients(xPhase, bilinear, out int left);
            ReadOnlySpan<short> vertical = GetCoefficients(yPhase, bilinear, out int above);
            int firstX = x - left;
            int firstY = y - above;
            if (vertical.IsEmpty)
            {
                PredictRows(reference, stride, height, firstX, firstY, horizontal, prediction, size, size, outputStride);
                return;
            }

            int rows = size + vertical.Length - 1;
            if (horizontal.IsEmpty && x >= 0 && x <= stride - size && firstY >= 0 && firstY <= height - rows)
            {
                FilterColumns(reference[(firstY * stride + x)..], stride, vertical, prediction, size, outputStride);
                return;
            }
            Span<byte> intermediate = stackalloc byte[(MacroblockSize + MaxTaps - 1) * MacroblockSize];
            PredictRows(reference, stride, height, firstX, firstY, horizontal, intermediate, size, rows, size);
            FilterColumns(intermediate, size, vertical, prediction, size, outputStride);
        }

        private static void FilterColumns(ReadOnlySpan<byte> source, int stride, ReadOnlySpan<short> coefficients,
            Span<byte> prediction, int size, int outputStride)
        {
            for (int row = 0; row < size; row++)
            {
                FilterRow(source[(row * stride)..], stride, coefficients, prediction.Slice(row * outputStride, size));
            }
        }

        private static ReadOnlySpan<short> GetCoefficients(int phase, bool bilinear, out int before)
        {
            before = 0;
            if (phase == 0)
            {
                return [];
            }
            if (bilinear)
            {
                return Bilinear.Slice(phase * 2, 2);
            }
            if ((phase & 1) != 0)
            {
                before = 1;
                return SixTap.Slice(phase * MaxTaps + 1, 4);
            }
            before = 2;
            return SixTap.Slice(phase * MaxTaps, MaxTaps);
        }

        private static void PredictRows(ReadOnlySpan<byte> reference, int stride, int height, int x, int y,
            ReadOnlySpan<short> coefficients, Span<byte> output, int size, int rows, int outputStride)
        {
            int sourceWidth = size + Math.Max(0, coefficients.Length - 1);
            bool interior = x >= 0 && x <= stride - sourceWidth;
            Span<byte> edge = stackalloc byte[MacroblockSize + MaxTaps - 1];
            for (int row = 0; row < rows; row++)
            {
                int sourceY = Math.Clamp(y + row, 0, height - 1);
                ReadOnlySpan<byte> source = reference.Slice(sourceY * stride, stride);
                Span<byte> destination = output.Slice(row * outputStride, size);
                scoped ReadOnlySpan<byte> samples;
                if (interior)
                {
                    samples = source.Slice(x, sourceWidth);
                }
                else
                {
                    for (int column = 0; column < sourceWidth; column++)
                    {
                        edge[column] = source[Math.Clamp(x + column, 0, stride - 1)];
                    }
                    samples = edge[..sourceWidth];
                }
                if (coefficients.IsEmpty)
                {
                    samples.CopyTo(destination);
                }
                else
                {
                    FilterRow(samples, 1, coefficients, destination);
                }
            }
        }

        // The largest positive and negative tap sums are 160 and -32. Centering the accumulator
        // keeps even the intermediate sums within [-24480, 24480] for every 8-bit input.
        private const int Bias = 128;
        private const short InitialSum = Rounding - (Bias << FilterBits);

        private static void FilterRow(ReadOnlySpan<byte> source, int step, ReadOnlySpan<short> coefficients, Span<byte> destination)
        {
            if (Vector256.IsHardwareAccelerated && destination.Length == MacroblockSize)
            {
                Vector256<short> sum = Vector256.Create(InitialSum);
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    Vector128<byte> bytes = MemoryMarshal.Read<Vector128<byte>>(source[(tap * step)..]);
                    sum += Vector256.WidenLower(bytes.ToVector256Unsafe()).AsInt16() * coefficients[tap];
                }
                Vector256<ushort> pixels = Clip(sum);
                Vector128<byte> result = Vector128.NarrowWithSaturation(pixels.GetLower(), pixels.GetUpper());
                MemoryMarshal.Write(destination, in result);
                return;
            }
            if (Vector128.IsHardwareAccelerated)
            {
                bool four = destination.Length == BlockSize;
                for (int column = 0; column < destination.Length; column += Vector128<short>.Count)
                {
                    Vector128<short> sum = Vector128.Create(InitialSum);
                    for (int tap = 0; tap < coefficients.Length; tap++)
                    {
                        ReadOnlySpan<byte> bytes = source[(column + tap * step)..];
                        Vector128<byte> packed = four
                            ? Vector128.CreateScalar(MemoryMarshal.Read<uint>(bytes)).AsByte()
                            : Vector128.CreateScalar(MemoryMarshal.Read<ulong>(bytes)).AsByte();
                        sum += Vector128.WidenLower(packed).AsInt16() * coefficients[tap];
                    }
                    Vector128<short> samples = (sum >> FilterBits) + Vector128.Create((short)Bias);
                    Vector128<ushort> positive = Vector128.Max(samples, Vector128<short>.Zero).AsUInt16();
                    Vector128<byte> result = Vector128.NarrowWithSaturation(positive, Vector128<ushort>.Zero);
                    if (four)
                    {
                        uint word = result.AsUInt32().ToScalar();
                        MemoryMarshal.Write(destination, in word);
                    }
                    else
                    {
                        ulong word = result.AsUInt64().ToScalar();
                        MemoryMarshal.Write(destination[column..], in word);
                    }
                }
                return;
            }

            for (int column = 0; column < destination.Length; column++)
            {
                int sum = Rounding;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    sum += source[column + tap * step] * coefficients[tap];
                }
                destination[column] = (byte)Math.Clamp(sum >> FilterBits, 0, 255);
            }
        }

        private static Vector256<ushort> Clip(Vector256<short> sum) =>
            Vector256.Max((sum >> FilterBits) + Vector256.Create((short)Bias), Vector256<short>.Zero).AsUInt16();
    }
}
