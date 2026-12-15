// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class MatroskaPacketIndexTests
    {
        [Fact]
        public Task InterleavedLacedPacketsRemainAddressableAcrossIndexPageBoundaries() => MatroskaPacketIndexTestInput.VerifyManyPacketsAsync();

        [Fact]
        public void PagedStoragePreservesTenThousandValuesAcrossGrowthBoundaries() => MatroskaIndexTableTestInput.VerifyPages();

        [Fact]
        public void RewoundPagesCanGrowIntoTheLastPartialPageWithoutExceedingTheBudget()
        {
            const int capacity = 12;
            MediaBufferAllocator allocator = new(4096);
            MatroskaIndexBudget budget = new(allocator, capacity * sizeof(long));
            using (MatroskaIndexTable<long> table = new(budget))
            {
                foreach (int size in new[] { 5, 2, 7, 9, 1, capacity, 4, capacity })
                {
                    table.Rewind();
                    for (int i = 0; i < size; i++)
                    {
                        table.Add(size * 100L + i);
                    }
                    Assert.Equal(size, table.Count);
                    for (int i = 0; i < size; i++)
                    {
                        Assert.Equal(size * 100L + i, table.Get(i));
                    }
                }
                Assert.Equal(0, budget.RemainingBytes);
                Assert.Throws<NotSupportedException>(() => table.Add(0));
                Assert.Equal(capacity, table.Count);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void PacketIndexRoundTripsLargeAndConstrainedPages(bool limitIndex, bool limitParent)
        {
            const int entries = 50_000;
            MediaBufferAllocator allocator = new(limitParent ? 512 * 1024 : long.MaxValue);
            MatroskaIndexBudget budget = new(allocator.CreateScope(long.MaxValue), limitIndex ? 512 * 1024 : int.MaxValue);
            using (MatroskaIndexTable<long> table = new(budget))
            {
                for (int i = 0; i < entries; i++) { table.Add(i * 37L); }
                long pageBytes = limitIndex || limitParent ? 4096 : 65536;
                Assert.InRange(allocator.AllocatedBytes, entries * sizeof(long), entries * sizeof(long) + pageBytes);
                for (int i = entries - 1; i >= 0; i--) { Assert.Equal(i * 37L, table.Get(i)); }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public Task SharedIndexBudgetAndPartialLastPageHaveExactBounds() => MatroskaIndexTableTestInput.VerifyBoundsAsync();

        [Fact]
        public Task BlockGroupKeepsReferencesNativeTimingAndDeferredBinaryRanges() => MatroskaBlockGroupTestInput.VerifyValuesAsync();

        [Fact]
        public Task BlockGroupRejectsDuplicateFieldsMissingBlockAndInvalidReferences() => MatroskaBlockGroupTestInput.VerifyInvalidAsync();

        [Fact]
        public Task PacketIndexPreservesPhysicalOrderTrackOrderAndEveryLacedFrame() => MatroskaPacketIndexTestInput.VerifyTrackOrderAsync();

        [Fact]
        public Task InvalidClustersTracksCountsAndAllocationFailuresReleaseIndexStorage() => MatroskaPacketIndexTestInput.VerifyInvalidAsync();

        [Fact]
        public Task ExplicitClusterChecksumPolicyStillValidatesCrcPlacementAndSize() => MatroskaPacketIndexTestInput.VerifyChecksumsAsync();

        [Fact]
        public Task UnknownClustersLateTimestampsAndExactByteQuotaAreSupported() => MatroskaPacketIndexTestInput.VerifyUnknownClustersAndExactQuotaAsync();

        [Fact]
        public Task PendingIndexCancellationReleasesPagesAndAllowsSourceReuse() => MatroskaPacketIndexTestInput.VerifyCancellationAsync();

        [Fact]
        public Task AllNinetySixIndependentPacketsSupportPhysicalAndReverseTrackLookup() => MatroskaPacketIndexReferenceInput.VerifyAsync();
    }
}
