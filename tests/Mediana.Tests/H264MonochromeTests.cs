// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Tests
{
    public class H264MonochromeTests
    {
        [Theory]
        [InlineData("cavlc8", 8)]
        [InlineData("cabac10", 10)]
        public Task NativeLumaAndReverseSeeksMatchIndependentDecoder(string coding, int bitDepth) =>
            H264ProfileSequenceTestInput.VerifyAsync(Mp4TestData.PathFor($"avc-monochrome-{coding}"),
                VideoPixelFormat.GetGray(bitDepth), 48, 32, 12, 12);
    }
}
