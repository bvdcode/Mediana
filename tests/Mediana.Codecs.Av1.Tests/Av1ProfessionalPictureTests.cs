// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Tests;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1ProfessionalPictureTests
    {
        [Theory]
        [InlineData("professional420", 0x6c)]
        [InlineData("professionalMono", 0x7c)]
        public void ReconstructsTwelveBitPicturesAcrossReferenceUpdates(string fixture, byte sampleLayout) =>
            Av1PictureSequenceTestInput.Verify(Path.Combine(AppContext.BaseDirectory, "Data"), fixture, [0x81, 0x40, sampleLayout, 0]);

        [Theory]
        [InlineData("professional422", false)]
        [InlineData("high444", true)]
        public void ReconstructsExtendedChromaAcrossReferenceUpdates(string fixture, bool fullChromaWidth)
        {
            string data = Path.Combine(AppContext.BaseDirectory, "Data");
            byte[] encoded = File.ReadAllBytes(Path.Combine(data, fixture + ".obu"));
            byte[] configuration = Av1CodecTests.Configuration(encoded, true);
            VideoPixelFormat format = fullChromaWidth ? VideoPixelFormat.Yuv444P10 : VideoPixelFormat.Yuv422P10;
            Av1PictureSequenceTestInput.Verify(data, fixture, configuration, expectedPixelFormat: format);
        }
    }
}
