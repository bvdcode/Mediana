// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Vp8
{
    internal static class Vp8InterPrediction
    {
        private const int BlockSize = 4;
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

        internal static void Predict(ReadOnlySpan<byte> reference, int stride, int height, int x, int y,
            Vp8MotionVector motion, int version, Span<byte> prediction)
        {
            x += motion.X >> 3;
            y += motion.Y >> 3;
            int xPhase = motion.X & 7;
            int yPhase = motion.Y & 7;
            if ((xPhase | yPhase) == 0 && x >= 0 && x <= stride - BlockSize && y >= 0 && y <= height - BlockSize)
            {
                int sourceOffset = y * stride + x;
                for (int row = 0; row < BlockSize; row++)
                {
                    reference.Slice(sourceOffset, BlockSize).CopyTo(prediction.Slice(row * BlockSize, BlockSize));
                    sourceOffset += stride;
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
                PredictRows(reference, stride, height, firstX, firstY, horizontal, prediction[..(BlockSize * BlockSize)]);
                return;
            }

            Span<byte> intermediate = stackalloc byte[(BlockSize + MaxTaps - 1) * BlockSize];
            int rows = BlockSize + vertical.Length - 1;
            PredictRows(reference, stride, height, firstX, firstY, horizontal, intermediate[..(rows * BlockSize)]);
            for (int row = 0; row < BlockSize; row++)
            {
                int offset = row * BlockSize;
                FilterFour(intermediate[offset..], BlockSize, vertical, prediction.Slice(offset, BlockSize));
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
            ReadOnlySpan<short> coefficients, Span<byte> output)
        {
            int rows = output.Length / BlockSize;
            int sourceWidth = BlockSize + Math.Max(0, coefficients.Length - 1);
            bool interior = x >= 0 && x <= stride - sourceWidth;
            Span<byte> edge = stackalloc byte[BlockSize + MaxTaps - 1];
            for (int row = 0; row < rows; row++)
            {
                int sourceY = Math.Clamp(y + row, 0, height - 1);
                ReadOnlySpan<byte> source = reference.Slice(sourceY * stride, stride);
                Span<byte> destination = output.Slice(row * BlockSize, BlockSize);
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
                    FilterFour(samples, 1, coefficients, destination);
                }
            }
        }

        private static void FilterFour(ReadOnlySpan<byte> source, int step, ReadOnlySpan<short> coefficients, Span<byte> destination)
        {
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
            {
                Vector128<int> sum = Vector128.Create(Rounding);
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    uint bytes = BinaryPrimitives.ReadUInt32LittleEndian(source[(tap * step)..]);
                    Vector128<int> samples = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalar(bytes).AsByte())).AsInt32();
                    sum += samples * coefficients[tap];
                }
                Vector128<int> clipped = Vector128.Min(Vector128.Max(sum >> FilterBits, Vector128<int>.Zero), Vector128.Create(255));
                Vector128<ushort> words = Vector128.Narrow(clipped.AsUInt32(), Vector128<uint>.Zero);
                uint packed = Vector128.Narrow(words, Vector128<ushort>.Zero).AsUInt32().ToScalar();
                BinaryPrimitives.WriteUInt32LittleEndian(destination, packed);
                return;
            }

            for (int column = 0; column < BlockSize; column++)
            {
                int sum = Rounding;
                for (int tap = 0; tap < coefficients.Length; tap++)
                {
                    sum += source[column + tap * step] * coefficients[tap];
                }
                destination[column] = (byte)Math.Clamp(sum >> FilterBits, 0, 255);
            }
        }
    }
}
