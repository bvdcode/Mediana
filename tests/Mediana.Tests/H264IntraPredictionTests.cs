// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264IntraPredictionTests
    {
        [Theory]
        [InlineData(0, new byte[] { 10, 20, 30, 40 }, new byte[] { 10, 20, 30, 40 })]
        [InlineData(1, new byte[] { 90, 90, 90, 90 }, new byte[] { 120, 120, 120, 120 })]
        [InlineData(2, new byte[] { 65, 65, 65, 65 }, new byte[] { 65, 65, 65, 65 })]
        [InlineData(3, new byte[] { 20, 30, 40, 50 }, new byte[] { 50, 60, 70, 78 })]
        [InlineData(4, new byte[] { 50, 23, 20, 30 }, new byte[] { 110, 100, 83, 50 })]
        [InlineData(5, new byte[] { 30, 15, 25, 35 }, new byte[] { 100, 50, 23, 20 })]
        [InlineData(6, new byte[] { 70, 50, 23, 20 }, new byte[] { 115, 110, 105, 100 })]
        [InlineData(7, new byte[] { 15, 25, 35, 45 }, new byte[] { 30, 40, 50, 60 })]
        [InlineData(8, new byte[] { 95, 100, 105, 110 }, new byte[] { 120, 120, 120, 120 })]
        public void DirectionalModesMatchNormativePredictionVectors(int mode, byte[] firstRow, byte[] lastRow)
        {
            byte[] output = new byte[16];
            H264IntraPrediction.Luma4x4(mode, [10, 20, 30, 40, 50, 60, 70, 80], [90, 100, 110, 120], 50, output);
            Assert.Equal(firstRow, output[..4]);
            Assert.Equal(lastRow, output[12..]);
            ushort[] wide = new ushort[16];
            H264IntraPrediction<ushort>.Luma4x4(mode, [522, 532, 542, 552, 562, 572, 582, 592], [602, 612, 622, 632], 562, wide, 1023);
            Assert.Equal(firstRow.Select(sample => (ushort)(sample + 512)), wide[..4]);
            Assert.Equal(lastRow.Select(sample => (ushort)(sample + 512)), wide[12..]);
        }

        [Theory]
        [InlineData(4)]
        [InlineData(8)]
        public void ByteDirectionalPredictionMatchesScalarForEveryAvailableReferenceCombination(int size) =>
            VerifyPredictions<byte>(size, byte.MaxValue);

        [Theory]
        [InlineData(4, 511)]
        [InlineData(8, 511)]
        [InlineData(4, 1023)]
        [InlineData(8, 1023)]
        [InlineData(4, 4095)]
        [InlineData(8, 4095)]
        [InlineData(4, 16383)]
        [InlineData(8, 16383)]
        public void WidePredictionsMatchScalarForEveryAvailableReferenceCombination(int size, int maximum) =>
            VerifyPredictions<ushort>(size, maximum);

        private static void VerifyPredictions<TSample>(int size, int maximum)
            where TSample : unmanaged, IBinaryInteger<TSample>
        {
            int[] top = new int[size * 2];
            int[] left = new int[size];
            int[] expected = new int[size * size];
            TSample[] actual = new TSample[expected.Length];
            Random random = new(4281);
            for (int trial = 0; trial <= 32; trial++)
            {
                for (int sample = 0; sample < top.Length; sample++)
                {
                    top[sample] = trial == 0 ? maximum : random.Next(maximum + 1);
                }
                for (int sample = 0; sample < left.Length; sample++)
                {
                    left[sample] = trial == 0 ? maximum : random.Next(maximum + 1);
                }
                TSample[] above = Array.ConvertAll(top, TSample.CreateChecked);
                TSample[] beside = Array.ConvertAll(left, TSample.CreateChecked);
                int cornerValue = trial == 0 ? maximum : random.Next(maximum + 1);
                for (int mask = 0; mask < 8; mask++)
                {
                    bool hasTop = (mask & 1) != 0;
                    bool hasLeft = (mask & 2) != 0;
                    int? corner = (mask & 4) != 0 ? cornerValue : null;
                    TSample? sampleCorner = corner.HasValue ? TSample.CreateChecked(cornerValue) : null;
                    for (int mode = 0; mode <= 8; mode++)
                    {
                        if (!H264IntraPrediction.IsLumaModeAvailable(mode, hasTop, hasLeft, corner.HasValue))
                        {
                            continue;
                        }
                        if (size == 4)
                        {
                            H264IntraPrediction<int>.Luma4x4(mode, hasTop ? top : [], hasLeft ? left : [], corner, expected, maximum);
                            H264IntraPrediction<TSample>.Luma4x4(mode, hasTop ? above : [], hasLeft ? beside : [], sampleCorner, actual, maximum);
                        }
                        else
                        {
                            H264IntraPrediction<int>.Luma8x8(mode, hasTop ? top : [], hasLeft ? left : [], corner, expected, maximum);
                            H264IntraPrediction<TSample>.Luma8x8(mode, hasTop ? above : [], hasLeft ? beside : [], sampleCorner, actual, maximum);
                        }
                        for (int sample = 0; sample < actual.Length; sample++)
                        {
                            Assert.Equal(expected[sample], int.CreateChecked(actual[sample]));
                        }
                    }
                }
            }
        }

        [Fact]
        public void ChromaDcUsesDifferentNeighboursInItsFourQuadrants()
        {
            byte[] output = new byte[64];
            H264IntraPrediction.Chroma8x8(0, [10, 10, 10, 10, 30, 30, 30, 30], [50, 50, 50, 50, 90, 90, 90, 90], null, output);
            Assert.Equal(new byte[] { 30, 30, 30, 30, 30, 30, 30, 30 }, output[..8]);
            Assert.Equal(new byte[] { 90, 90, 90, 90, 60, 60, 60, 60 }, output[56..]);
        }

        [Theory]
        [InlineData(1, 8, false)]
        [InlineData(1, 10, true)]
        [InlineData(2, 8, true)]
        [InlineData(2, 10, false)]
        public void AdaptiveChromaDcChecksEachLeftReferenceGroup(int chroma, int depth, bool excludeTop)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 2,
                HeightInMapUnits = 1,
                MbAdaptiveFrameField = true,
                ChromaFormat = chroma,
                LumaBitDepth = depth,
                ChromaBitDepth = depth
            };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(1 << 20), H264SliceKind.B);
            picture.Grid.SetFieldPair(0, false);
            picture.Grid.SetFieldPair(2, true);
            picture.Modes.Fill(0);
            picture.MarkStationarySkip(0, excludeTop ? 0 : 16, 1, 0, -1);

            int neighbour = depth == 8 ? 80 : 693;
            if (depth == 8)
            {
                picture.Plane(1).Fill((byte)neighbour);
            }
            else
            {
                MemoryMarshal.Cast<byte, ushort>(picture.Plane(1)).Fill((ushort)neighbour);
            }

            int height = picture.ChromaMacroblockHeight;
            byte[] output = new byte[picture.ChromaMacroblockBytes];
            picture.PredictMacroblock(1, 8, height, 0, output, constrained: true);
            picture.Plane(2).Clear();
            byte[] pair = new byte[2 * output.Length];
            picture.PredictChromaMacroblock(8, height, 0, pair, constrained: true);
            Assert.Equal<byte>(output, pair.AsSpan(0, output.Length));
            ReadOnlySpan<byte> red = pair.AsSpan(output.Length);
            ReadOnlySpan<ushort> redWide = MemoryMarshal.Cast<byte, ushort>(red);
            ReadOnlySpan<ushort> highPrecision = MemoryMarshal.Cast<byte, ushort>(output);
            for (int i = 0; i < 8 * height; i++)
            {
                bool top = i < 8 * height / 2;
                int expected = top == excludeTop ? 1 << (depth - 1) : neighbour;
                int actual = depth == 8 ? output[i] : highPrecision[i];
                Assert.Equal(expected, actual);
                Assert.Equal(top == excludeTop ? 1 << (depth - 1) : 0, depth == 8 ? red[i] : redWide[i]);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        public void DirectionalModesRejectUnavailableNeighbours(int mode) =>
            Assert.Throws<InvalidDataException>(() => H264IntraPrediction.Luma4x4(mode, [], [], null, new byte[16]));

        [Fact]
        public void DcAndPlanePredictionHandleBordersRoundingAndClipping()
        {
            byte[] output = new byte[256];
            H264IntraPrediction.Luma16x16(2, [], [], null, output);
            Assert.All(output, sample => Assert.Equal(128, sample));
            H264IntraPrediction.Luma4x4(2, [10, 20, 30, 40], [], null, output);
            Assert.All(output[..16], sample => Assert.Equal(25, sample));
            H264IntraPrediction.Luma16x16(3,
                [0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255],
                [0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255], 0, output);
            Assert.Equal(0, output[0]);
            Assert.Equal(255, output[255]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void Luma16PredictionWritesOnlyTheDestinationColumns(int mode)
        {
            const int stride = 53;
            byte[] top = new byte[16];
            byte[] left = new byte[16];
            Random random = new(125);
            random.NextBytes(top);
            random.NextBytes(left);
            byte[] expected = new byte[256];
            byte[] actual = new byte[stride * 16];
            actual.AsSpan().Fill(37);

            H264IntraPrediction.Luma16x16(mode, top, left, 10, expected);
            H264IntraPrediction<byte>.Luma16x16(mode, top, left, 10, actual, byte.MaxValue, stride);

            for (int row = 0; row < 16; row++)
            {
                Assert.True(expected.AsSpan(row * 16, 16).SequenceEqual(actual.AsSpan(row * stride, 16)));
                Assert.False(actual.AsSpan(row * stride + 16, stride - 16).ContainsAnyExcept((byte)37));
            }
        }

        [Theory]
        [InlineData(8, 8)]
        [InlineData(8, 16)]
        [InlineData(16, 16)]
        public void BytePlaneMatchesScalarWithPositiveAndNegativeGradients(int width, int height)
        {
            byte[] top = new byte[width];
            byte[] left = new byte[height];
            byte[] actual = new byte[width * height];
            ushort[] expected = new ushort[actual.Length];
            Random random = new(512);
            for (int trial = 0; trial < 64; trial++)
            {
                random.NextBytes(top);
                random.NextBytes(left);
                byte corner = (byte)random.Next(256);
                ushort[] wideTop = Array.ConvertAll(top, sample => (ushort)sample);
                ushort[] wideLeft = Array.ConvertAll(left, sample => (ushort)sample);
                if (width == 16)
                {
                    H264IntraPrediction.Luma16x16(3, top, left, corner, actual);
                    H264IntraPrediction<ushort>.Luma16x16(3, wideTop, wideLeft, corner, expected, byte.MaxValue);
                }
                else
                {
                    H264IntraPrediction.Chroma(3, top, left, corner, actual, height);
                    H264IntraPrediction<ushort>.Chroma(3, wideTop, wideLeft, corner, expected, height, byte.MaxValue);
                }
                Assert.Equal(expected.Select(sample => (byte)sample), actual);
            }
        }
    }
}
