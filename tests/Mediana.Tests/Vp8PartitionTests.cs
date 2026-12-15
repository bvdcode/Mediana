// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Vp8;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class Vp8PartitionTests
    {
        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 127)]
        public void FramePreservesModeAndSeparatedLumaDc(bool keyFrame, int q)
        {
            MediaBufferAllocator allocator = new(16384);
            using Vp8FrameWriter frame = new(43, 17, keyFrame, allocator);
            frame.Begin(q, 73);
            frame.Modes.Literal(51, 8);
            short[] coefficients = new short[16];
            coefficients[0] = 41;
            Assert.False(Vp8CoefficientWriter.Write(frame.Tokens, coefficients, 0, 0));
            coefficients[1] = -11;
            Assert.True(Vp8CoefficientWriter.Write(frame.Tokens, coefficients, 0, 1));
            frame.Finish();
            byte[] data = new byte[frame.Length];
            frame.CopyTo(data);
            Vp8FrameHeader header = new(data, default);
            Assert.Equal(keyFrame, header.KeyFrame);
            Assert.True(header.RefreshLast);
            Assert.Equal(keyFrame, header.RefreshGolden);
            Assert.Equal(keyFrame, header.RefreshAlternate);
            Assert.False(header.RefreshEntropy);
            Assert.Equal(73, header.SkipProbability);
            Assert.Equal(q, header.Quantizers[0]);
            Assert.Equal(51, header.Control.Literal(8));
            int[] decoded = new int[16];
            Assert.False(Vp8CoefficientReader.Read(header.Tokens[0], header.Probabilities, decoded, 0, 0, 1, 1));
            Assert.True(Vp8CoefficientReader.Read(header.Tokens[0], header.Probabilities, decoded, 0, 1, 1, 1));
            Assert.Equal(0, decoded[0]);
            Assert.Equal(-11, decoded[1]);
        }
    }
}
