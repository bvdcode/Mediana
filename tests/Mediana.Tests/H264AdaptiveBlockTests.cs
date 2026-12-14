// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class H264AdaptiveBlockTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void BlockMetadataMatchesSampleMappingAcrossPairAndSliceBoundaries(int chroma)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 2,
                HeightInMapUnits = 2,
                MbAdaptiveFrameField = true,
                ChromaFormat = chroma
            };
            for (int mask = 0; mask < 8; mask++)
            {
                using H264Picture picture = new(sequence, new MediaBufferAllocator(65536), H264SliceKind.P);
                Random random = new(8714);
                for (int block = 0; block < picture.Modes.Length; block++)
                {
                    picture.Modes[block] = (byte)random.Next(10);
                }
                for (int plane = 0; plane < picture.PlaneCount; plane++)
                {
                    Span<byte> counts = picture.Counts(plane);
                    for (int block = 0; block < counts.Length; block++)
                    {
                        counts[block] = random.Next(2) == 0 ? (byte)0 : (byte)random.Next(1, 17);
                    }
                }

                picture.Grid.SetFieldPair(2, (mask & 1) != 0);
                picture.Grid.SetFieldPair(4, (mask & 2) != 0);
                picture.Grid.SetFieldPair(6, (mask & 4) != 0);
                for (int first = 0; first <= 6; first += 2)
                {
                    picture.FirstMacroblock = first;
                    for (int plane = 0; plane < picture.PlaneCount; plane++)
                    {
                        CheckPair(picture, plane);
                    }
                }
            }
        }

        private static void CheckPair(H264Picture picture, int plane)
        {
            int width = 16 / picture.HorizontalScale(plane);
            int height = 16 / picture.VerticalScale(plane);
            for (int y = 2 * height; y < 4 * height; y += 4)
            {
                for (int x = width; x < 2 * width; x += 4)
                {
                    int? left = Index(picture, plane, x, y, -1, 0);
                    int? top = Index(picture, plane, x, y, 0, -1);
                    int? a = left.HasValue ? picture.Counts(plane)[left.Value] : null;
                    int? b = top.HasValue ? picture.Counts(plane)[top.Value] : null;
                    int count = ((a + b + 1) >> 1) ?? a ?? b ?? 0;
                    Assert.Equal(count, picture.NeighbourCount(plane, x, y));
                    for (int missing = 0; missing <= 1; missing++)
                    {
                        int context = ((a ?? missing) > 0 ? 1 : 0) + ((b ?? missing) > 0 ? 2 : 0);
                        Assert.Equal(context, picture.MappedCodedBlockContext(plane, x, y, missing == 1));
                    }
                    if (plane == 0)
                    {
                        int leftMode = left.HasValue ? picture.Modes[left.Value] : -1;
                        int topMode = top.HasValue ? picture.Modes[top.Value] : -1;
                        int expected = leftMode < 0 || topMode < 0 ? 2
                            : Math.Min(leftMode == H264Picture.InterMode ? 2 : leftMode,
                                topMode == H264Picture.InterMode ? 2 : topMode);
                        Assert.Equal(expected, picture.PredictedMode(x, y));
                        bool inter = leftMode == H264Picture.InterMode || topMode == H264Picture.InterMode;
                        Assert.Equal(inter ? 2 : expected, picture.PredictedMode(x, y, true));
                    }
                }
            }
        }

        private static int? Index(H264Picture picture, int plane, int x, int y, int dx, int dy)
        {
            if (picture.Neighbour(plane, x, y, dx, dy) is not H264NeighbourLocation block)
            {
                return null;
            }
            (int originX, int originY) = picture.Grid.Position(block.Address);
            return picture.BlockIndex(plane, originX / picture.HorizontalScale(plane) + block.X,
                originY / picture.VerticalScale(plane) + block.Y);
        }
    }
}
