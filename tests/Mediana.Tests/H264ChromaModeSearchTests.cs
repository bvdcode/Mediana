// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264ChromaModeSearchTests
    {
        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(16, 0, 0)]
        [InlineData(0, 16, 0)]
        [InlineData(16, 16, 0)]
        [InlineData(32, 32, 5)]
        [InlineData(16, 16, 5)]
        public void ScoredModesMatchScalarSearchAndRetainWinningSamples(int x, int y, int firstMacroblock)
        {
            MediaBufferAllocator allocator = new(65536);
            VideoFormat format = H264EncoderTests.Format(64, 64);
            using H264Encoder encoder = H264Encoder.Create(format, new(1, 1000), allocator);
            H264Configuration configuration = H264Configuration.Parse(encoder.Stream.Configuration.Span);
            using H264Picture picture = new(configuration.Sequences[0], allocator, H264SliceKind.I);
            picture.FirstMacroblock = firstMacroblock;
            picture.Modes.Fill(2);
            Span<byte> source = stackalloc byte[128];
            Span<byte> candidate = stackalloc byte[128];
            Span<byte> expectedPrediction = stackalloc byte[128];
            Span<byte> actualPrediction = stackalloc byte[144];
            Random random = new(81521);
            bool left = picture.IsInCurrentSlice(x - 1, y);
            bool top = picture.IsInCurrentSlice(x, y - 1);
            bool corner = left && top && picture.IsInCurrentSlice(x - 1, y - 1);
            for (int iteration = 0; iteration < 80; iteration++)
            {
                random.NextBytes(picture.Plane(1));
                random.NextBytes(picture.Plane(2));
                random.NextBytes(source);
                if (iteration == 0)
                {
                    picture.Plane(1).Fill(124);
                    picture.Plane(2).Fill(201);
                }
                else if (iteration % 5 == 0 && corner)
                {
                    picture.PredictChromaMacroblock(x / 2, y / 2, (iteration / 5) % 4, source);
                }
                int expectedMode = 0;
                int expectedDifference = int.MaxValue;
                for (int mode = 0; mode < 4; mode++)
                {
                    if ((mode == 1 && !left) || (mode == 2 && !top) || (mode == 3 && !corner))
                    {
                        continue;
                    }
                    picture.PredictChromaMacroblock(x / 2, y / 2, mode, candidate);
                    int difference = 0;
                    for (int index = 0; index < source.Length; index++)
                    {
                        difference += Math.Abs(source[index] - candidate[index]);
                    }
                    if (difference < expectedDifference)
                    {
                        expectedMode = mode;
                        expectedDifference = difference;
                        candidate.CopyTo(expectedPrediction);
                    }
                }
                actualPrediction.Fill(107);
                Assert.Equal(expectedMode, H264ChromaModeSearch.Select(picture, x, y, source, actualPrediction, out int actualDifference));
                Assert.Equal(expectedDifference, actualDifference);
                Assert.True(expectedPrediction.SequenceEqual(actualPrediction[..128]));
                Assert.False(actualPrediction[128..].ContainsAnyExcept((byte)107));
            }
        }
    }
}
