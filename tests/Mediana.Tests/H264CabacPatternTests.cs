// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class H264CabacPatternTests
    {
        [Fact]
        public void InferredSkipNeighboursDoNotReplaceTheDecodedPairMode()
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 1, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(65536);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            picture.Grid.SetFieldPair(0, false);
            using H264CabacMacroblockState state = new(picture, allocator);
            state.Types[0] = H264CabacMacroblockState.Skipped;
            Assert.Equal(2, state.SkipContext(3, currentPairField: false));
            picture.Grid.SetFieldPair(2, true);
            Assert.Equal(0, state.Left(3));
            Assert.Equal(-1, state.Top(3));
            Assert.Equal(0, state.SkipContext(3));
            Assert.Equal(2, state.SkipContext(3, currentPairField: false));
            Assert.Equal(0, state.SkipContext(3));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(4)]
        [InlineData(6)]
        public void AdaptiveContextsMatchPerBlockNeighbours(int first)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(65536);
            for (int fields = 0; fields < 8; fields++)
            {
                using H264Picture picture = new(sequence, allocator, H264SliceKind.B);
                picture.Grid.SetFieldPair(0, false);
                picture.Grid.SetFieldPair(2, (fields & 1) != 0);
                picture.Grid.SetFieldPair(4, (fields & 2) != 0);
                picture.Grid.SetFieldPair(6, (fields & 4) != 0);
                using H264CabacMacroblockState state = new(picture, allocator, first);
                for (int sample = 0; sample < 64; sample++)
                {
                    for (int neighbour = 0; neighbour < 7; neighbour++)
                    {
                        int value = (sample + neighbour * 13) % 64;
                        state.Types[neighbour] = value switch
                        {
                            < 48 => H264CabacMacroblockState.Inter,
                            < 56 => H264CabacMacroblockState.Skipped,
                            _ => 25
                        };
                        state.Patterns[neighbour] = (byte)(value < 48 ? value : 0);
                    }
                    CheckContexts(picture, state, first, 6);
                    CheckContexts(picture, state, first, 7);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void CheckContexts(H264Picture picture, H264CabacMacroblockState state, int first, int address)
        {
            (int left, int top) = state.PatternNeighbours(address);
            Assert.Equal(ChromaPattern(picture, state, first, address, -1, 0), left >> 4);
            Assert.Equal(ChromaPattern(picture, state, first, address, 0, -1), top >> 4);
            for (int pattern = 0; pattern < 16; pattern++)
            {
                for (int block = 0; block < 4; block++)
                {
                    int x = (block & 1) * 8;
                    int y = (block >> 1) * 8;
                    int expected = 73 + Condition(picture, state, first, address, x - 1, y, pattern) +
                        2 * Condition(picture, state, first, address, x, y - 1, pattern);
                    int actual = block switch
                    {
                        0 => H264CabacPatternContexts.TopLeftLuma(left, top),
                        1 => H264CabacPatternContexts.TopRightLuma(top, pattern),
                        2 => H264CabacPatternContexts.BottomLeftLuma(left, pattern),
                        3 => H264CabacPatternContexts.BottomRightLuma(pattern),
                        _ => throw new ArgumentOutOfRangeException(nameof(block))
                    };
                    Assert.Equal(expected, actual);
                }
            }
        }

        private static int Condition(H264Picture picture, H264CabacMacroblockState state, int first, int address,
            int x, int y, int current)
        {
            if (picture.Grid.Neighbour(address, x, y, 16, 16, first) is not H264NeighbourLocation neighbour)
            {
                return 0;
            }
            int index = (neighbour.Y / 8) * 2 + neighbour.X / 8;
            int pattern = neighbour.Address == address ? current : StoredPattern(state, neighbour.Address);
            return (pattern & (1 << index)) == 0 ? 1 : 0;
        }

        private static int ChromaPattern(H264Picture picture, H264CabacMacroblockState state, int first, int address,
            int x, int y) => picture.Grid.Neighbour(address, x, y, 16, 16, first) is H264NeighbourLocation neighbour
                ? StoredPattern(state, neighbour.Address) >> 4 : 0;

        private static int StoredPattern(H264CabacMacroblockState state, int address) => state.Types[address] switch
        {
            25 => 47,
            H264CabacMacroblockState.Skipped => 0,
            _ => state.Patterns[address]
        };
    }
}
