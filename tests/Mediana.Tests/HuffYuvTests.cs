// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class HuffYuvTests
    {
        [Theory]
        [InlineData("median")]
        [InlineData("rgb")]
        [InlineData("alpha")]
        public Task DecodesAndSeeksToIndependentPictures(string variant) =>
            HuffYuvTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport"), variant);
    }
}
