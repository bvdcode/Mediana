// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class UtVideoTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task DecodesAndSeeksToIndependentPictures(bool alpha) =>
            UtVideoTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport"), alpha);
    }
}
