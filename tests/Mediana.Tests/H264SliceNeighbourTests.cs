// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264SliceNeighbourTests
    {
        [Theory]
        [InlineData(4, true, false)]
        [InlineData(4, false, false)]
        [InlineData(8, true, false)]
        [InlineData(8, false, false)]
        [InlineData(4, true, true)]
        [InlineData(4, false, true)]
        [InlineData(8, true, true)]
        [InlineData(8, false, true)]
        public void IntraModeGroupsRespectSliceAndInterNeighbours(int blockSize, bool constrained, bool adaptive)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            H264SequenceParameterSet sequence = adaptive
                ? Sequence() with { FrameMbsOnly = false, MbAdaptiveFrameField = true, Height = 96 }
                : Sequence();
            using H264Picture expected = new(sequence, allocator, H264SliceKind.I);
            using H264Picture actual = new(sequence, allocator, H264SliceKind.I);
            if (adaptive)
            {
                for (int address = 0; address < actual.Layout.MacroblockCount; address += 2)
                {
                    bool field = (address & 2) != 0;
                    actual.Grid.SetFieldPair(address, field);
                    expected.Grid.SetFieldPair(address, field);
                }
            }
            Span<H264IntraModeCode> syntax = stackalloc H264IntraModeCode[256 / (blockSize * blockSize)];
            Random random = new(18734);
            for (int first = 0; first <= 4; first++)
            {
                actual.FirstMacroblock = expected.FirstMacroblock = adaptive ? first * 2 : first;
                for (int trial = 0; trial < 32; trial++)
                {
                    int originY = adaptive ? 32 + trial % 2 * 16 : 16;
                    for (int index = 0; index < expected.Modes.Length; index++)
                    {
                        expected.Modes[index] = (byte)random.Next(H264Picture.InterMode + 1);
                    }
                    expected.Modes.CopyTo(actual.Modes);
                    for (int index = 0; index < syntax.Length; index++)
                    {
                        syntax[index] = random.Next(2) == 0 ? H264IntraModeCode.UsePrediction : new((byte)random.Next(8));
                        (int dx, int dy) = H264Picture.LumaBlockPosition(blockSize == 8 ? index * 4 : index);
                        int mode = syntax[index].Resolve(expected.PredictedMode(16 + dx, originY + dy, constrained));
                        for (int y = 0; y < blockSize; y += 4)
                        {
                            for (int x = 0; x < blockSize; x += 4)
                            {
                                expected.SetLumaMode(16 + dx + x, originY + dy + y, mode);
                            }
                        }
                    }
                    actual.SetIntraModes(16, originY, syntax, constrained);
                    Assert.Equal<byte>(expected.Modes, actual.Modes);
                }
            }
        }

        [Fact]
        public void RowSlicesBorrowOneSyntaxBufferWithoutSharingPredictionContexts()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (H264Picture picture = new(Sequence(), allocator, H264SliceKind.B))
            using (WritableMediaBuffer syntax = H264CabacMacroblockState.Allocate(picture, allocator))
            {
                long allocated = allocator.AllocatedBytes;
                using H264CabacMacroblockState second = new(picture, allocator, 3, syntax.Memory);
                using (H264CabacMacroblockState first = new(picture, allocator, 0, syntax.Memory))
                {
                    Assert.Equal(allocated, allocator.AllocatedBytes);
                    first.Types[0] = H264CabacMacroblockState.Inter;
                    first.Patterns[0] = 7;
                    first.DcFlags[0] = 1;
                    Assert.Equal(-1, second.Top(3));
                    Assert.Equal(0, second.SkipContext(3));
                    second.Types[3] = H264CabacMacroblockState.Direct;
                    second.Patterns[3] = 9;
                    Assert.Equal(7, first.Patterns[0]);
                }
                Assert.Equal(allocated, allocator.AllocatedBytes);
                Assert.Equal(H264CabacMacroblockState.Direct, syntax.Span[3]);
                Assert.Equal(3, second.Top(6));
                Assert.Equal(9, second.PatternNeighbours(6).Top);
                Assert.Equal(0, second.DcCondition(3, 0, false));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void SliceStartingInsideARowCannotUseEarlierReconstructedSamples()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            H264SequenceParameterSet sequence = Sequence();
            using (H264Picture picture = new(sequence, allocator, H264SliceKind.P))
            {
                picture.Plane(0).Fill(80);
                picture.Modes.Clear();
                picture.Counts(0).Fill(7);
                picture.SetMotion(H264ReferenceList.L0, 0, 0, 48, 48, 0, 12, 16);
                picture.Modes.Fill(H264Picture.InterMode);
                picture.FirstMacroblock = 4;
                Assert.False(picture.MotionAt(H264ReferenceList.L0, 15, 16).Available);
                Assert.False(picture.MotionAt(H264ReferenceList.L0, 16, 15).Available);
                Assert.True(picture.MotionAt(H264ReferenceList.L0, 19, 16).Available);
                Assert.Equal(0, picture.NeighbourCount(0, 16, 16));
                Assert.Equal(7, picture.NeighbourCount(0, 20, 16));
                byte[] prediction = new byte[256];
                picture.PredictMacroblock(0, 16, 16, 2, prediction);
                Assert.All(prediction, value => Assert.Equal(128, value));
                using H264CabacMacroblockState state = new(picture, allocator, 4);
                Assert.Equal(-1, state.Left(4));
                Assert.Equal(-1, state.Top(4));
                Assert.Equal(4, state.Left(5));
                Assert.Equal(4, state.Top(7));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void ReferenceIndicesAreResolvedWithinTheirOwnSlices()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (H264Picture first = new(Sequence(), allocator, H264SliceKind.P))
            using (H264Picture second = new(Sequence(), allocator, H264SliceKind.P))
            using (H264Picture picture = new(Sequence(), allocator, H264SliceKind.P))
            {
                picture.CaptureReferences(0, [new(first, 0, new(0, 0))], []);
                picture.CaptureReferences(4, [new(second, 1, new(2, 2))], []);
                Assert.Same(first.Identity, picture.ReferenceIdentity(H264ReferenceList.L0, 0, 3));
                Assert.Same(second.Identity, picture.ReferenceIdentity(H264ReferenceList.L0, 0, 4));
                picture.Modes.Fill(H264Picture.InterMode);
                picture.ReferenceIndices(H264ReferenceList.L0).Clear();
                Assert.Equal(1, H264Deblocking.BoundaryStrength(picture, 16, 16, true, true, null));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        [InlineData(9)]
        public void ReferenceListsMustStartAtTheFirstMacroblock(int firstMacroblock)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (H264Picture picture = new(Sequence(), allocator, H264SliceKind.P))
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => picture.CaptureReferences(firstMacroblock, [], []));
                picture.CaptureReferences(0, [], []);
                Assert.Empty(picture.ReferenceLists(0).L0);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(9)]
        public void InvalidSliceReferenceStartsCannotCorruptExistingMappings(int firstMacroblock)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            using (H264Picture first = new(Sequence(), allocator, H264SliceKind.P))
            using (H264Picture second = new(Sequence(), allocator, H264SliceKind.P))
            using (H264Picture picture = new(Sequence(), allocator, H264SliceKind.P))
            {
                picture.CaptureReferences(0, [new(first, 0, new(0, 0))], []);
                picture.CaptureReferences(4, [new(second, 1, new(2, 2))], []);
                Assert.Throws<ArgumentOutOfRangeException>(() => picture.CaptureReferences(firstMacroblock, [], []));
                Assert.Same(first.Identity, picture.ReferenceIdentity(H264ReferenceList.L0, 0, 3));
                Assert.Same(second.Identity, picture.ReferenceIdentity(H264ReferenceList.L0, 0, 4));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        public void DeblockingUsesTheCurrentSliceControlAtVerticalAndHorizontalBoundaries(int control, bool vertical)
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            H264SequenceParameterSet sequence = Sequence() with
            {
                WidthInMbs = vertical ? 2 : 1,
                HeightInMapUnits = vertical ? 1 : 2,
                Width = vertical ? 32 : 16,
                Height = vertical ? 16 : 32
            };
            H264PictureParameterSet parameters = new(0, 0, false, false, 26, 0, 0, true, false, false, false, 1, 1, false, 0);
            H264SliceHeader first = new(sequence, parameters);
            H264SliceHeader second = first with { FirstMacroblock = 1, DeblockingIdc = control };
            using (H264Picture picture = new(sequence, allocator, H264SliceKind.I))
            {
                picture.Modes.Fill(2);
                picture.Quantizers.Fill(36);
                for (int y = 0; y < picture.Height; y++)
                {
                    for (int x = 0; x < picture.Width; x++)
                    {
                        picture.Plane(0)[y * picture.Width + x] = (vertical ? x : y) < 16 ? (byte)80 : (byte)100;
                    }
                }
                H264Deblocking.Apply(picture, new H264SliceRegion[] { new(first, 1), new(second, 2) }, default);
                int position = vertical ? 16 : 16 * picture.Width;
                Assert.Equal(control == 0, picture.Plane(0)[position] < 100);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static H264SequenceParameterSet Sequence() => new()
        {
            WidthInMbs = 3,
            HeightInMapUnits = 3,
            FrameMbsOnly = true,
            Width = 48,
            Height = 48
        };
    }
}
