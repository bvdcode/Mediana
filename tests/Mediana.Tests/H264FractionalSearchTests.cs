// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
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
        [InlineData(16)]
        [InlineData(32)]
        public void IntegerMotionReferenceRetainsOnlyIntegerAndCoarseSamples(int range)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, FrameMbsOnly = true, Width = 32, Height = 32 };
            MediaBufferAllocator allocator = new(1024 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            new Random(7130).NextBytes(picture.Plane(0));
            long pictureBytes = allocator.AllocatedBytes;
            using (H264MotionReference integer = new(picture, range, allocator, shareTiles: true, integerMotionSearch: true))
            {
                integer.Prepare(picture, default);
                Assert.Equal(integer.Samples.Length + integer.QuarterLuma.Length, allocator.AllocatedBytes - pictureBytes);
                Assert.Equal(range > H264MotionReference.LocalSearchRange, integer.HasQuarterLuma);
                Assert.True(integer.Horizontal.IsEmpty && integer.Vertical.IsEmpty && integer.Diagonal.IsEmpty);
                using H264MotionReference fractional = new(picture, range, allocator);
                fractional.Prepare(picture, default);
                Assert.True(fractional.Samples.SequenceEqual(integer.Samples));
                Assert.True(fractional.QuarterLuma.SequenceEqual(integer.QuarterLuma));
            }
            Assert.Equal(pictureBytes, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(5, -3, false, false)]
        [InlineData(-4, 8, false, false)]
        [InlineData(57, -41, true, false)]
        [InlineData(5, -3, false, true)]
        [InlineData(57, -41, true, true)]
        public void FastSearchHonorsPrecisionAndReturnsItsSelectedPrediction(int motionX, int motionY, bool colocated, bool integerMotionSearch)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, FrameMbsOnly = true, Width = 32, Height = 32 };
            MediaBufferAllocator allocator = new(1024 * 1024);
            using H264Picture reference = new(sequence, allocator, H264SliceKind.P);
            using H264Picture target = new(sequence, allocator, H264SliceKind.P);
            using H264MotionReference prepared = new(reference, 16, allocator, integerMotionSearch: integerMotionSearch);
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

            if (integerMotionSearch)
            {
                Assert.Equal(0, (result.X | result.Y) & 3);
                H264PredictionBlock.Read(reference, 0, x, y, 16, 16, result.X, result.Y, expected[..256]);
                H264PredictionBlock.Read(reference, 1, x, y, 16, 16, result.X, result.Y, expected.Slice(256, 64));
                H264PredictionBlock.Read(reference, 2, x, y, 16, 16, result.X, result.Y, expected.Slice(320, 64));
                Assert.Equal(BlockDifference.SumPackedMacroblock(samples, expected), result.Difference);
            }
            else
            {
                Assert.Equal((motionX, motionY, 2), result);
            }
            Assert.Equal(H264MotionSearch.VectorBits(result.X - causal.X, result.Y - causal.Y), vectorBits);
            Assert.True(expected.SequenceEqual(actual));
        }
    }
}
