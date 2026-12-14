// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    public class Vc3Tests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");

        [Fact]
        public Task ReadsMovAndSeeksToIndependentPictures() => Vc3TestInput.VerifyMovAsync(Root);

        [Fact]
        public Task ReadsElementaryFramesWithExplicitTiming() => Vc3TestInput.VerifyElementaryAsync(Root);

        [Fact]
        public Task ReadsAvidMatteWithoutChangingColorPlanes() => Vc3TestInput.VerifyMatteAsync(Root);
    }
}
