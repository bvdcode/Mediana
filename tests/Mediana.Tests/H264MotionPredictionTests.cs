// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264MotionPredictionTests
    {
        [Theory]
        [InlineData(8, 8)]
        [InlineData(4, 8)]
        [InlineData(8, 4)]
        [InlineData(4, 4)]
        public void SubpartitionsReuseLocationsButReadMotionAfterEarlierBlocks(int width, int height)
        {
            using H264Picture picture = CreatePicture();
            H264MotionRegion area = H264MotionRegion.Locate(picture, 16, 16, 8, 8);
            Span<H264MotionRegion> regions = stackalloc H264MotionRegion[4];
            int count = area.Subdivide(picture, width, height, regions);
            Assert.Equal(64 / (width * height), count);
            for (int index = 0; index < count; index++)
            {
                int x = 16 + index % (8 / width) * width;
                int y = 16 + index / (8 / width) * height;
                ref readonly H264MotionRegion region = ref regions[index];
                Assert.Equal((x, y, width, height), (region.X, region.Y, region.Width, region.Height));
                Assert.Equal(new H264MotionLocation(x - 1, y, false, false), region.Left);
                Assert.Equal(new H264MotionLocation(x, y - 1, false, false), region.Top);
                picture.SetMotion(H264ReferenceList.L0, x - 4, y, 4, 4, index, 17 + index, -13);
                H264PartitionMotion result = region.Resolve(picture, H264ReferenceList.L0, index, 0, (-1, 2));
                Assert.Equal(new H264PartitionMotion(index, 16 + index, -11), result);
            }
        }

        [Fact]
        public void MotionLookupPreservesAvailabilityAndFullVectorValues()
        {
            Assert.Equal(525640, H264MotionLookupTestInput.Verify());
        }

        [Fact]
        public void MedianAndUniqueReferenceMatchUseAvailableNeighbours()
        {
            using H264Picture picture = CreatePicture();
            picture.SetMotion(H264ReferenceList.L0, 12, 16, 4, 4, 0, 4, 20);
            picture.SetMotion(H264ReferenceList.L0, 16, 12, 4, 4, 1, 12, 4);
            picture.SetMotion(H264ReferenceList.L0, 32, 12, 4, 4, 0, 8, 12);
            Assert.Equal((8, 12), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 16, 0, 0));
            Assert.Equal((12, 4), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 16, 1, 0));
            Assert.Equal((8, 12), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 16, 2, 0));
        }

        [Fact]
        public void MissingTopRightUsesTopLeftAndTopRowUsesTheLeftVector()
        {
            using H264Picture picture = CreatePicture();
            picture.SetMotion(H264ReferenceList.L0, 12, 0, 4, 4, 0, -7, 9);
            Assert.Equal((-7, 9), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 0, 16, 16, 0, 0));
            picture.SetMotion(H264ReferenceList.L0, 12, 12, 4, 4, 2, 31, -17);
            Assert.Equal((31, -17), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 16, 2, 0));
        }

        [Fact]
        public void SplitMacroblocksPreferTheSpecifiedEdgeNeighbour()
        {
            using H264Picture picture = CreatePicture();
            picture.SetMotion(H264ReferenceList.L0, 12, 16, 4, 4, 0, 4, 20);
            picture.SetMotion(H264ReferenceList.L0, 16, 12, 4, 4, 0, 12, 4);
            picture.SetMotion(H264ReferenceList.L0, 24, 12, 4, 4, 0, 8, 12);
            Assert.Equal((12, 4), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 8, 0, 0));
            Assert.Equal((4, 20), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 16, 8, 0, 1));
            Assert.Equal((4, 20), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 8, 16, 0, 0));
            Assert.Equal((8, 12), H264MotionPrediction.Predict(picture, H264ReferenceList.L0, 16, 16, 8, 16, 0, 1));
        }

        [Fact]
        public void SkipUsesZeroAtBordersOrBesideAnUnmovedReferenceZero()
        {
            using H264Picture picture = CreatePicture();
            Assert.Equal((0, 0), H264MotionPrediction.Skip(picture, 16, 0));
            picture.SetMotion(H264ReferenceList.L0, 12, 16, 4, 4, 0, 4, 20);
            picture.SetMotion(H264ReferenceList.L0, 16, 12, 4, 4, 0, 0, 0);
            Assert.Equal((0, 0), H264MotionPrediction.Skip(picture, 16, 16));
            picture.SetMotion(H264ReferenceList.L0, 16, 12, 4, 4, 0, 12, 4);
            picture.SetMotion(H264ReferenceList.L0, 32, 12, 4, 4, 0, 8, 12);
            Assert.Equal((8, 12), H264MotionPrediction.Skip(picture, 16, 16));
        }

        [Fact]
        public void IdenticalSkipNeighboursOnlyDetermineTheMedianWhenTheyMatchReferenceZero()
        {
            using H264Picture picture = CreatePicture();
            picture.SetMotion(H264ReferenceList.L0, 32, 12, 4, 4, 0, -8, 11);
            for (int reference = 0; reference <= 1; reference++)
            {
                picture.SetMotion(H264ReferenceList.L0, 12, 16, 4, 4, reference, 6, -3);
                picture.SetMotion(H264ReferenceList.L0, 16, 12, 4, 4, reference, 6, -3);
                Assert.Equal(reference == 0 ? (6, -3) : (-8, 11), H264MotionPrediction.Skip(picture, 16, 16));
            }
        }

        [Fact]
        public void AdaptiveSkipKeepsTheWidenedVerticalPredictorInCodingPictures()
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 3,
                HeightInMapUnits = 1,
                FrameMbsOnly = false,
                MbAdaptiveFrameField = true
            };
            using H264Picture picture = H264Picture.CreateForCoding(sequence, new MediaBufferAllocator(1 << 20), H264SliceKind.P);
            picture.Grid.SetFieldPair(0, true);
            picture.Grid.SetFieldPair(2, false);
            picture.Grid.SetFieldPair(4, false);
            picture.SetMotion(H264ReferenceList.L0, 0, 0, 16, 32, 1, 4, short.MaxValue);
            picture.SetMotion(H264ReferenceList.L0, 16, 0, 16, 16, 1, 2, -1);

            (int x, int y) = H264MotionPrediction.Skip(picture, 16, 16);
            Assert.Equal((4, 2 * short.MaxValue), (x, y));
            picture.SetMotion(H264ReferenceList.L0, 16, 16, 16, 16, 0, x, y);
            Assert.Equal(new H264MotionSample(true, 0, x, y), picture.MotionAt(H264ReferenceList.L0, 16, 16));
        }

        [Fact]
        public void ConstrainedIntraPredictionExcludesReconstructedInterNeighbours()
        {
            using H264Picture picture = CreatePicture();
            picture.SetMotion(H264ReferenceList.L0, 0, 16, 16, 16, 0, 0, 0);
            picture.SetMotion(H264ReferenceList.L0, 16, 0, 16, 16, 0, 0, 0);
            for (int index = 0; index < picture.Modes.Length; index++)
            {
                if (picture.Modes[index] == (H264Picture.InterMode | 128))
                {
                    picture.Modes[index] = H264Picture.InterMode;
                }
            }
            picture.Plane(0).Fill(80);
            picture.Plane(1).Fill(80);
            byte[] luma = new byte[256];
            picture.PredictMacroblock(0, 16, 16, 2, luma);
            Assert.All(luma, value => Assert.Equal(80, value));
            picture.PredictMacroblock(0, 16, 16, 2, luma, constrained: true);
            Assert.All(luma, value => Assert.Equal(128, value));
            byte[] small = new byte[16];
            picture.PredictLuma4x4(16, 16, 2, small, constrained: true);
            Assert.All(small, value => Assert.Equal(128, value));
            byte[] chroma = new byte[64];
            picture.PredictMacroblock(1, 8, 8, 0, chroma, constrained: true);
            Assert.All(chroma, value => Assert.Equal(128, value));
        }

        private static H264Picture CreatePicture() => new(new H264SequenceParameterSet
        {
            WidthInMbs = 3,
            HeightInMapUnits = 3,
            FrameMbsOnly = true,
            Width = 48,
            Height = 48
        }, new MediaBufferAllocator(1024 * 1024), H264SliceKind.P);
    }
}
