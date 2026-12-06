// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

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
    }
}
