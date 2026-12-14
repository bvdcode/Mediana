// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Vp8;

namespace Mediana.Tests
{
    public class Vp8SubpixelPredictionTests
    {
        private static ReadOnlySpan<short> SixTap =>
        [
            0, 0, 128, 0, 0, 0,
            0, -6, 123, 12, -1, 0,
            2, -11, 108, 36, -8, 1,
            0, -9, 93, 50, -6, 0,
            3, -16, 77, 77, -16, 3,
            0, -6, 50, 93, -9, 0,
            1, -8, 36, 108, -11, 2,
            0, -1, 12, 123, -6, 0,
        ];

        [Theory]
        [InlineData(0, 16, 16)]
        [InlineData(0, 29, 19)]
        [InlineData(1, 8, 8)]
        [InlineData(2, 29, 19)]
        [InlineData(3, 16, 16)]
        public void AllPhasesMatchTheTwoPassReferenceAcrossPictureEdges(int version, int stride, int height)
        {
            byte[] reference = new byte[stride * height];
            Random random = new(6386);
            random.NextBytes(reference);
            int[] xPositions = [-5, -1, 0, 2, stride / 2, stride - 4, stride - 1, stride + 2];
            int[] yPositions = [-5, -1, 0, 2, height / 2, height - 4, height - 1, height + 2];
            Span<byte> expected = stackalloc byte[16];
            Span<byte> destination = stackalloc byte[24];
            destination.Fill(0xA5);
            Span<byte> actual = destination.Slice(4, 16);

            foreach (int y in yPositions)
            {
                foreach (int x in xPositions)
                {
                    for (int fy = 0; fy < 8; fy++)
                    {
                        for (int fx = 0; fx < 8; fx++)
                        {
                            Vp8MotionVector mv = new((x - 2) * 8 + fx, (y - 3) * 8 + fy);
                            Vp8InterPrediction.Predict(reference, stride, height, 2, 3, mv, version, actual);
                            ReferencePredict(reference, stride, height, x, y, fx, fy, version, expected);
                            if (!actual.SequenceEqual(expected))
                            {
                                Assert.Fail($"VP8 version {version}, origin ({x}, {y}), phase ({fx}, {fy}).");
                            }
                        }
                    }
                }
            }
            Assert.Equal(0xA5A5A5A5u, BinaryPrimitives.ReadUInt32LittleEndian(destination));
            Assert.Equal(0xA5A5A5A5u, BinaryPrimitives.ReadUInt32LittleEndian(destination[20..]));
        }

        [Theory]
        [InlineData(8, 0)]
        [InlineData(16, 0)]
        [InlineData(8, 1)]
        [InlineData(16, 1)]
        [InlineData(8, 2)]
        [InlineData(16, 2)]
        [InlineData(8, 3)]
        [InlineData(16, 3)]
        public void WholePlanePredictionMatchesIndependentBlocksAndPreservesPadding(int size, int version)
        {
            const int stride = 37;
            const int height = 29;
            const int outputStride = 21;
            byte[] reference = new byte[stride * height];
            Random random = new(6386);
            random.NextBytes(reference);
            for (int index = 0; index < reference.Length / 2; index++)
            {
                reference[index] = index % 6 is 1 or 4 ? (byte)0 : (byte)255;
            }

            Span<byte> expected = stackalloc byte[outputStride * size + 2];
            Span<byte> actual = stackalloc byte[expected.Length];
            Span<byte> tile = stackalloc byte[16];
            expected.Fill(0xA5);
            (int X, int Y)[] positions = [(-6, -3), (-1, 6), (0, 0), (6, 3), (9, 9),
                (stride - size, height - size), (stride - 1, height + 3)];
            foreach ((int x, int y) in positions)
            {
                for (int phase = 0; phase < 64; phase++)
                {
                    int fx = phase % 8;
                    int fy = phase / 8;
                    Vp8MotionVector motion = new((x - 8) * 8 + fx, (y - 8) * 8 + fy);
                    actual.Fill(0xA5);
                    Vp8InterPrediction.Predict(reference, stride, height, 8, 8, motion, version, actual[1..], size, outputStride);
                    for (int by = 0; by < size; by += 4)
                    {
                        for (int bx = 0; bx < size; bx += 4)
                        {
                            ReferencePredict(reference, stride, height, x + bx, y + by, fx, fy, version, tile);
                            for (int line = 0; line < 4; line++)
                            {
                                tile.Slice(line * 4, 4).CopyTo(expected.Slice(1 + (by + line) * outputStride + bx, 4));
                            }
                        }
                    }
                    if (!actual.SequenceEqual(expected))
                    {
                        Assert.Fail($"Origin ({x}, {y}), phase ({fx}, {fy}).");
                    }
                }
            }
        }

        private static void ReferencePredict(ReadOnlySpan<byte> reference, int stride, int height,
            int x, int y, int fx, int fy, int version, Span<byte> prediction)
        {
            Span<byte> horizontal = stackalloc byte[36];
            int tapCount = version == 0 ? 6 : 2;
            int before = version == 0 ? 2 : 0;
            for (int row = 0; row < 4 + tapCount - 1; row++)
            {
                int sourceRow = Math.Clamp(y + row - before, 0, height - 1) * stride;
                for (int column = 0; column < 4; column++)
                {
                    int sum = 64;
                    for (int tap = 0; tap < tapCount; tap++)
                    {
                        int sourceX = Math.Clamp(x + column + tap - before, 0, stride - 1);
                        sum += reference[sourceRow + sourceX] * Weight(fx, tap, version);
                    }
                    horizontal[row * 4 + column] = (byte)Math.Clamp(sum >> 7, 0, 255);
                }
            }
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    int sum = 64;
                    for (int tap = 0; tap < tapCount; tap++)
                    {
                        sum += horizontal[(row + tap) * 4 + column] * Weight(fy, tap, version);
                    }
                    prediction[row * 4 + column] = (byte)Math.Clamp(sum >> 7, 0, 255);
                }
            }
        }

        private static int Weight(int phase, int tap, int version) =>
            version == 0 ? SixTap[phase * 6 + tap] : (tap == 0 ? 8 - phase : phase) * 16;
    }
}
