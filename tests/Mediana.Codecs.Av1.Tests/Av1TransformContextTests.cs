// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1TransformContextTests
    {
        [Fact]
        public void EveryTransformGeometryHasACompleteCoefficientScan()
        {
            ReadOnlySpan<int> widths = [4, 8, 16, 32, 64, 4, 8, 8, 16, 16, 32, 32, 64, 4, 16, 8, 32, 16, 64];
            ReadOnlySpan<int> heights = [4, 8, 16, 32, 64, 8, 4, 16, 8, 32, 16, 64, 32, 16, 4, 32, 8, 64, 16];
            Span<bool> visited = stackalloc bool[1024];
            for (int index = 0; index < widths.Length; index++)
            {
                Av1TransformSize size = new(widths[index], heights[index]);
                Assert.Equal(index, size.Index);
                Assert.Equal(size, Av1TransformSize.FromIndex(index));
                ReadOnlySpan<ushort> scan = Av1CoefficientTables.Scan(size.CodedWidth, size.CodedHeight);
                Assert.Equal(size.CodedWidth * size.CodedHeight, scan.Length);
                Assert.Equal(0, scan[0]);
                visited.Clear();
                foreach (ushort position in scan)
                {
                    Assert.InRange(position, 0, scan.Length - 1);
                    Assert.False(visited[position]);
                    visited[position] = true;
                }
                if (index > 0)
                {
                    Assert.True(size.Split.Width * size.Split.Height < size.Width * size.Height);
                    Assert.InRange(size.Split.Index, 0, 18);
                }
            }
        }

        [Fact]
        public void CoefficientScanPrefixesCoverTheirLastCodedRow()
        {
            for (int index = 0; index < Av1TransformSize.Count; index++)
            {
                Av1TransformSize size = Av1TransformSize.FromIndex(index);
                ReadOnlySpan<ushort> scan = Av1CoefficientTables.Scan(size.CodedWidth, size.CodedHeight);
                int defaultRow = 0;
                int columnMajorRow = 0;
                for (int ordinal = 0; ordinal < scan.Length; ordinal++)
                {
                    defaultRow = Math.Max(defaultRow, scan[ordinal] / size.CodedWidth);
                    columnMajorRow = Math.Max(columnMajorRow, ordinal % size.CodedHeight);
                    Assert.Equal(defaultRow + 1, Av1CoefficientTables.CodedRows(size, 0, ordinal + 1));
                    Assert.Equal(columnMajorRow + 1, Av1CoefficientTables.CodedRows(size, 1, ordinal + 1));
                    Assert.Equal(ordinal / size.CodedWidth + 1, Av1CoefficientTables.CodedRows(size, 2, ordinal + 1));
                }
            }
        }

        [Fact]
        public void TransformMetadataUsesTheExistingMotionGridExtent()
        {
            Assert.Equal(16, Unsafe.SizeOf<Av1MotionBlock>());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(21)]
        [InlineData(61)]
        [InlineData(121)]
        public void CompleteSizeContextsAreValidAndReferenceLoadResetsOnlyCounters(int quantizer)
        {
            ushort[] initialized = new ushort[Av1DefaultCdfs.Count];
            Av1TileProbabilities.Initialize(initialized, quantizer);
            int start = 0;
            foreach (int counter in Av1DefaultCdfs.CounterOffsets)
            {
                Av1Cdf.Validate(initialized.AsSpan(start, counter - start + 1));
                initialized[counter] = 17;
                start = counter + 1;
            }
            Assert.Equal(initialized.Length, start);
            ushort[] loaded = new ushort[initialized.Length];
            Av1TileProbabilities.Initialize(loaded, 255, initialized);
            foreach (int counter in Av1DefaultCdfs.CounterOffsets)
            {
                Assert.Equal(0, loaded[counter]);
                Assert.Equal(17, initialized[counter]);
                initialized[counter] = 0;
            }
            Assert.Equal(initialized, loaded);
        }
    }
}
