// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class FfvHuffTests
    {
        public static IEnumerable<object[]> Variants => FfvHuffTestInput.Variants.Select(variant => new object[] { variant });

        [Theory]
        [MemberData(nameof(Variants))]
        public Task DecodesAndSeeksToIndependentPictures(string variant) =>
            FfvHuffTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport"), variant);
    }
}
