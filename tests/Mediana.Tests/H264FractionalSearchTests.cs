// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Tests
{
    public class H264FractionalSearchTests
    {
        [Fact]
        public void VectorDifferencesMatchEveryBytePairAndMixedLaneSums() => H264SampleDifferenceTestInput.Verify();

        [Fact]
        public void PairedChromaCostsMatchBilinearPredictionAtAllPhasesBordersAndCutoffs() =>
            Assert.Equal(660480, H264ChromaDifferenceTestInput.Verify());

        [Fact]
        public void CandidateEvaluationPreservesEveryRowRejectionBoundaryAndExactTies() => H264LumaCandidateTestInput.Verify();

        [Fact]
        public void PreparedNeighborhoodsMatchIndependentConvolutionAtAllOffsetsAndBorders() => H264LumaNeighborhoodTestInput.Verify();

        [Fact]
        public void ShortIntermediateFilteringMatchesWideConvolutionAcrossItsCompleteDomain() =>
            Assert.Equal(334904, H264ShortInterpolationTestInput.Verify());

        [Fact]
        public void RepeatedNeighborhoodPreparationAndReadAllocateNoHeapStorage() => H264LumaNeighborhoodTestInput.VerifyAllocation();

        [Fact]
        public async Task SearchMatchesIndependentVectorsPredictionsAndSourceOwnership() => await H264MotionSearchTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data", "H264"));

        [Fact]
        public void SpatialAndTemporalSeedsRecoverTranslationsWithoutExceedingTheSearchRange() => H264MotionSeedingTestInput.Verify();

        [Theory]
        [InlineData(5, -3, false)]
        [InlineData(-4, 8, false)]
        [InlineData(57, -41, true)]
        public void FastSearchReturnsTheCompleteRetainedPredictorAndItsDifference(int motionX, int motionY, bool colocated)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, FrameMbsOnly = true, Width = 32, Height = 32 };
            MediaBufferAllocator allocator = new(1024 * 1024);
            using H264Picture reference = new(sequence, allocator, H264SliceKind.P);
            using H264Picture target = new(sequence, allocator, H264SliceKind.P);
            using H264MotionReference prepared = new(reference, 16, allocator);
            const int x = 0;
            const int y = 16;
            Span<byte> expected = stackalloc byte[384];
            Random random = new(138021);
            for (int plane = 0; plane < 3; plane++)
            {
                random.NextBytes(reference.Plane(plane));
                int offset = plane == 0 ? 0 : 256 + (plane - 1) * 64;
                int length = plane == 0 ? 256 : 64;
                H264PredictionBlock.Read(reference, plane, x, y, 16, 16, motionX, motionY, expected.Slice(offset, length));
            }
            if (colocated)
            {
                reference.SetMotion(H264ReferenceList.L0, x, y, 16, 16, 0, motionX, motionY);
            }
            prepared.Prepare(reference, default);

            Span<byte> samples = stackalloc byte[384];
            expected.CopyTo(samples);
            samples[3] ^= 1;
            samples[306] ^= 1;
            Span<byte> actual = stackalloc byte[384];
            (int X, int Y) causal = colocated ? (0, 0) : (motionX, motionY);
            (int X, int Y, int Difference) result = H264MotionSearch.SelectWithDifference<H264FastMacroblockAnalysis>(
                new H264SourceMacroblock(samples), reference, target, x, y, 16, actual, default, prepared, 26,
                out int vectorBits, lumaFirst: true, preparedPredictor: causal);

            Assert.Equal((motionX, motionY, 2), result);
            Assert.Equal(H264MotionSearch.VectorBits(motionX - causal.X, motionY - causal.Y), vectorBits);
            Assert.True(expected.SequenceEqual(actual));
        }
    }
}
