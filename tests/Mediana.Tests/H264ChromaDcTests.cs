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
