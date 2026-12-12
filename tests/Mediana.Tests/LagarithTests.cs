// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class LagarithTests
    {
        [Theory]
        [InlineData("alpha")]
        [InlineData("yuy2")]
        [InlineData("yv12")]
        [InlineData("yv12-runs")]
        public Task DecodesAndSeeksToIndependentPictures(string variant) =>
            LagarithTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport"), variant);
    }
}
