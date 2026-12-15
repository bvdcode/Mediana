// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264ChromaDcTests
    {
        [Theory]
        [InlineData(8, 8)]
        [InlineData(16, 8)]
        [InlineData(8, 10)]
        [InlineData(16, 14)]
        public void InPlacePredictionMatchesIndependentSampleAveragesForEveryEdgeMask(int height, int depth)
        {
            const int Pitch = 38;
            const int Start = Pitch + 5;
            int maximum = (1 << depth) - 1;
            int[] levels = [int.MinValue, int.MaxValue, -33, 32, 31, -32, 8192, -3200];
            int[] input = new int[Pitch * (height + 1)];
            Random random = new(1945);
            for (int index = 0; index < input.Length; index++)
            {
                input[index] = random.Next(maximum + 1);
            }
            for (int mask = 0; mask < 1 << (height / 4 + 2); mask++)
            {
                H264ChromaDcEdges edges = new(Start, Pitch, (mask & 1) != 0, (mask & 2) != 0, mask >> 2);
                for (int count = 0; count <= height / 2; count += height / 2)
                {
                    int[] expected = (int[])input.Clone();
                    for (int block = 0; block < height / 2; block++)
                    {
                        int column = (block % 2) * 4;
                        int row = (block / 2) * 4;
                        int value = ExpectedPrediction(input, edges, mask, column, row, depth);
                        int delta = count == 0 ? 0 : (int)(((long)levels[block] + 32) >> 6);
                        for (int i = 0; i < 4; i++)
                        {
                            expected.AsSpan(Start + (row + i) * Pitch + column, 4).Fill(Math.Clamp(value + delta, 0, maximum));
                        }
                    }
                    if (depth == 8)
                    {
                        byte[] bytes = Array.ConvertAll(input, sample => (byte)sample);
                        edges.Write<byte>(bytes, bytes.AsSpan(Start), Pitch, height, levels.AsSpan(0, count), maximum);
                        Assert.Equal(expected, Array.ConvertAll(bytes, sample => (int)sample));
                    }
                    else
                    {
                        ushort[] words = Array.ConvertAll(input, sample => (ushort)sample);
                        edges.Write<ushort>(words, words.AsSpan(Start), Pitch, height, levels.AsSpan(0, count), maximum);
                        Assert.Equal(expected, Array.ConvertAll(words, sample => (int)sample));
                    }
                }
            }
        }

        private static int ExpectedPrediction(int[] input, H264ChromaDcEdges edges, int mask, int column, int row, int depth)
        {
            bool top = (mask & (1 << (column / 4))) != 0;
            bool left = (mask & (4 << (row / 4))) != 0;
            int sum = 0;
            int samples = 0;
            for (int i = 0; i < 4; i++)
            {
                if (top && (!left || column > 0 || row == 0))
                {
                    sum += input[edges.Position - edges.Pitch + column + i];
                    samples++;
                }
                if (left && (!top || column == 0 || row > 0))
                {
                    sum += input[edges.Position + (row + i) * edges.Pitch - 1];
                    samples++;
                }
            }
            return samples == 0 ? 1 << (depth - 1) : (sum + samples / 2) / samples;
        }

        [Theory]
        [InlineData(1, 8)]
        [InlineData(1, 9)]
        [InlineData(1, 10)]
        [InlineData(1, 12)]
        [InlineData(1, 14)]
        [InlineData(2, 8)]
        [InlineData(2, 10)]
        [InlineData(2, 12)]
        [InlineData(2, 14)]
        public void DcOnlyReconstructionMatchesIndividualBlocksInBothPairLayouts(int chroma, int depth)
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
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture actual = new(sequence, allocator, H264SliceKind.I);
            using H264Picture expected = new(sequence, allocator, H264SliceKind.I);
            int height = actual.ChromaMacroblockHeight;
            int blocks = actual.ChromaMacroblockSamples / 16;
            byte[] prediction = new byte[actual.ChromaMacroblockBytes * 2];
            int[] dc = new int[blocks * 2];
            int[] corrections = [int.MinValue, int.MaxValue, -33, -32, 31, 32, -10240, 19072, 0];
            int[] zeros = new int[15];
            Random random = new(7709);
            for (int plane = 1; plane <= 2; plane++)
            {
                actual.Counts(plane).Fill(7);
            }

            for (int address = 0; address < 4; address++)
            {
                bool field = address >= 2;
                int x = address / 2 * 8;
                int y = address % 2 * height;
                actual.Grid.SetFieldPair(address & ~1, field);
                expected.Grid.SetFieldPair(address & ~1, field);
                random.NextBytes(prediction);
                if (depth > 8)
                {
                    foreach (ref ushort sample in MemoryMarshal.Cast<byte, ushort>(prediction))
                    {
                        sample &= (ushort)actual.MaximumSample;
                    }
                }
                for (int i = 0; i < dc.Length; i++)
                {
                    dc[i] = corrections[(address * dc.Length + i) % corrections.Length];
                }
                actual.WritePairedChromaDc(x, y, prediction, dc);
                for (int plane = 1; plane <= 2; plane++)
                {
                    for (int block = 0; block < blocks; block++)
                    {
                        int dx = block % 2 * 4;
                        int dy = block / 2 * 4;
                        int start = (plane - 1) * actual.ChromaMacroblockBytes + (dy * 8 + dx) * actual.SampleBytes;
                        expected.Reconstruct4x4(plane, x + dx, y + dy, prediction.AsSpan(start), 8, zeros, 0,
                            dc[(plane - 1) * blocks + block], field);
                    }
                    Assert.True(expected.Plane(plane).SequenceEqual(actual.Plane(plane)));
                }
            }
            Assert.False(actual.Counts(1).ContainsAnyExcept((byte)0));
            Assert.False(actual.Counts(2).ContainsAnyExcept((byte)0));
        }
    }
}
