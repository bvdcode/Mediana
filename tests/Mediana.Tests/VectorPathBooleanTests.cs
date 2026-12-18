// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;

namespace Mediana.Tests
{
    public class VectorPathBooleanTests
    {
        [Fact]
        public void CombineRejectsInvalidArgumentsEvenForEmptyPaths()
        {
            VectorPath path = new();
            Assert.Throws<ArgumentOutOfRangeException>("rule", () => path.Combine(path, PathBooleanOperation.Union, (FillRule)42));
            Assert.Throws<ArgumentOutOfRangeException>("operation", () => path.Combine(path, (PathBooleanOperation)42));
            Assert.Throws<ArgumentOutOfRangeException>("tolerance", () => path.Combine(path, PathBooleanOperation.Union, tolerance: float.NaN));
        }

        [Theory]
        [InlineData(PathBooleanOperation.Union, true, true)]
        [InlineData(PathBooleanOperation.Intersection, true, false)]
        [InlineData(PathBooleanOperation.Difference, false, false)]
        [InlineData(PathBooleanOperation.ExclusiveOr, false, true)]
        public void CombineUsesBothWindingCounts(PathBooleanOperation operation, bool nonZero, bool evenOdd)
        {
            VectorPath twice = new VectorPath().Rectangle(0, 0, 4, 4).Rectangle(0, 0, 4, 4);
            VectorPath once = new VectorPath().Rectangle(0, 0, 4, 4);
            Assert.Equal(nonZero, twice.Combine(once, operation, FillRule.NonZero).CommandCount > 0);
            Assert.Equal(evenOdd, twice.Combine(once, operation, FillRule.EvenOdd).CommandCount > 0);
        }
    }
}
