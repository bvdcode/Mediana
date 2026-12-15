// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class H264IntraSelectionTests
    {
        [Theory]
        [InlineData(8, false)]
        [InlineData(8, true)]
        [InlineData(24, false)]
        public void TopRightGroupsRespectIntraAvailabilityAndPictureEdges(int x, bool constrained)
        {
            using H264Picture picture = new(new H264SequenceParameterSet
            {
                WidthInMbs = 2,
                HeightInMapUnits = 2,
                FrameMbsOnly = true
            }, new MediaBufferAllocator(65536), H264SliceKind.I);
            picture.Modes.Clear();
            Span<byte> pixels = picture.Plane(0);
            for (int column = 0; column < picture.Width; column++)
            {
                pixels[7 * picture.Width + column] = (byte)column;
            }
            if (x + 8 < picture.Width)
            {
                picture.Modes[picture.BlockIndex(0, x + 8, 7)] = H264Picture.InterMode;
                picture.Modes[picture.BlockIndex(0, x + 12, 7)] = byte.MaxValue;
            }
            Span<byte> top = stackalloc byte[16];
            Span<byte> left = stackalloc byte[8];
            Assert.True(picture.ReadLumaNeighbours(x, 8, 8, top, left, constrained).HasTop);
            int available = constrained || x + 8 == picture.Width ? 8 : 12;
            for (int i = 0; i < top.Length; i++)
            {
                Assert.Equal((byte)(x + (i < available ? i : 7)), top[i]);
            }
        }

        [Theory]
        [InlineData(false, 0)]
        [InlineData(false, 1)]
        [InlineData(true, 0)]
        [InlineData(true, 1)]
        public void MixedLeftEdgesFollowPhysicalRowsAndConstrainedModes(bool field, int parity)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 1, MbAdaptiveFrameField = true };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(65536), H264SliceKind.P);
            picture.Grid.SetFieldPair(0, !field);
            picture.Grid.SetFieldPair(2, field);
            picture.Modes.Clear();
            for (int row = 0; row < 32; row++)
            {
                picture.Plane(0)[row * picture.Width + 15] = (byte)(row + 1);
            }

            Span<byte> top = stackalloc byte[16];
            Span<byte> left = stackalloc byte[8];
            Assert.True(picture.ReadLumaNeighbours(16, parity * 16, 8, top, left, true).HasLeft);
            for (int row = 0; row < left.Length; row++)
            {
                int source = field ? 2 * row + parity : 16 * parity + row;
                Assert.Equal(source + 1, left[row]);
            }

            int unavailable = field ? 12 : 16 + parity * 8;
            picture.Modes[picture.BlockIndex(0, 15, unavailable)] = H264Picture.InterMode;
            Assert.False(picture.ReadLumaNeighbours(16, parity * 16, 8, top, left, true).HasLeft);
            Assert.True(picture.ReadLumaNeighbours(16, parity * 16, 8, top, left, false).HasLeft);
        }

        [Theory]
        [InlineData(false, 0)]
        [InlineData(false, 1)]
        [InlineData(true, 0)]
        [InlineData(true, 1)]
        public void AlignedEdgesCheckEveryContributingBlock(bool field, int parity)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, MbAdaptiveFrameField = true };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(65536), H264SliceKind.P);
            for (int pair = 0; pair < 8; pair += 2)
            {
                picture.Grid.SetFieldPair(pair, field);
            }
            picture.Modes.Clear();
            int y = 32 + parity * 16;
            H264MappedIntraEdges edges = new(picture, 0, 16, y, true);
            Span<byte> samples = stackalloc byte[16];
            Assert.True(edges.Read(0, -1, samples));
            Assert.True(edges.Read(-1, 0, samples));
            for (int index = 0; index < 16; index += 4)
            {
                int above = picture.BlockIndex(0, 16 + index, field ? y - 17 : y - 1);
                picture.Modes[above] = H264Picture.InterMode;
                Assert.False(edges.Read(0, -1, samples));
                picture.Modes[above] = 0;
                int beside = picture.BlockIndex(0, 15, y + index);
                picture.Modes[beside] = byte.MaxValue;
                Assert.False(edges.Read(-1, 0, samples));
                picture.Modes[beside] = 0;
            }
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(3, true)]
        public void MixedChromaEdgesCheckAllContributingModes(int chroma, bool field)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 2,
                HeightInMapUnits = 1,
                MbAdaptiveFrameField = true,
                ChromaFormat = chroma
            };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(65536), H264SliceKind.P);
            picture.Grid.SetFieldPair(0, !field);
            picture.Grid.SetFieldPair(2, field);
            picture.Modes.Clear();
            int width = 16 / picture.HorizontalScale(1);
            int height = picture.ChromaMacroblockHeight;
            for (int parity = 0; parity < 2; parity++)
            {
                H264MappedIntraEdges edges = new(picture, 1, width, parity * height, true);
                for (int start = 0; start < height; start++)
                {
                    int contributing = 0;
                    for (int row = start; row < height; row++)
                    {
                        int physical = field ? 2 * row + parity : row + parity * height;
                        H264NeighbourLocation source = picture.Grid.SampleLocation(width - 1, physical, width, height)!.Value;
                        contributing |= 1 << (source.Address * 4 + source.Y * 4 / height);
                        for (int mode = 0; mode < 8; mode++)
                        {
                            int block = picture.BlockIndex(0, 15, mode * 4);
                            picture.Modes[block] = H264Picture.InterMode;
                            Assert.Equal((contributing & (1 << mode)) == 0, edges.CanRead(-1, start, row - start + 1));
                            picture.Modes[block] = 0;
                        }
                    }
                }
            }
        }

        [Fact]
        public void PredictedFirstTraversalPreservesScalarMinimumAndEveryTie()
        {
            MediaBufferAllocator allocator = new(1048576);
            using (H264Picture picture = new(new H264SequenceParameterSet
            {
                WidthInMbs = 2,
                HeightInMapUnits = 2,
                FrameMbsOnly = true
            }, allocator, H264SliceKind.I))
            {
                Random random = new(71093);
                byte[] input = new byte[64];
                byte[] top = new byte[8], left = new byte[4];
                byte[] candidate = new byte[16], expected = new byte[16], actual = new byte[20];
                for (int predicted = 0; predicted < 9; predicted++)
                {
                    for (int sample = 0; sample < 256; sample++)
                    {
                        picture.Modes.Fill((byte)predicted);
                        random.NextBytes(picture.Plane(0));
                        random.NextBytes(input);
                        if (sample < 9)
                        {
                            picture.ReadLumaNeighbours(8, 8, 4, top, left);
                            H264IntraPrediction.Luma4x4(sample, top, left, picture.Plane(0)[7 * 32 + 7], candidate);
                            for (int row = 0; row < 4; row++)
                            {
                                candidate.AsSpan(row * 4, 4).CopyTo(input.AsSpan(row * 16, 4));
                            }
                        }
                        if (sample == 9)
                        {
                            picture.Plane(0).Fill(128);
                            input.AsSpan().Fill(128);
                        }
                        picture.ReadLumaNeighbours(8, 8, 4, top, left);
                        int minimum = int.MaxValue, expectedMode = -1;
                        for (int mode = 0; mode < 9; mode++)
                        {
                            H264IntraPrediction.Luma4x4(mode, top, left, picture.Plane(0)[7 * 32 + 7], candidate);
                            int difference = 0;
                            for (int row = 0; row < 4; row++)
                            {
                                for (int column = 0; column < 4; column++)
                                {
                                    difference += Math.Abs(input[row * 16 + column] - candidate[row * 4 + column]);
                                }
                            }
                            if (difference < minimum || (difference == minimum && mode == predicted))
                            {
                                minimum = difference;
                                expectedMode = mode;
                                candidate.CopyTo(expected, 0);
                            }
                        }
                        actual.AsSpan().Fill(197);
                        int selected = H264IntraModeSelection.Select(input, picture, 8, 8, actual.AsSpan(2, 16));
                        Assert.Equal(expectedMode, selected);
                        Assert.True(expected.AsSpan().SequenceEqual(actual.AsSpan(2, 16)));
                        Assert.All(actual[..2], value => Assert.Equal(197, value));
                        Assert.All(actual[^2..], value => Assert.Equal(197, value));
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
