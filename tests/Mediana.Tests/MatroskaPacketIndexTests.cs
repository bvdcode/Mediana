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
