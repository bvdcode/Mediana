// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264DeblockingAdaptiveTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void MasksMatchIndividualStrengthsAcrossPairsAndSlices(bool field, bool captured)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 3, HeightInMapUnits = 2, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.B);
            using H264Picture first = new(sequence, allocator, H264SliceKind.P);
            using H264Picture second = new(sequence, allocator, H264SliceKind.P);
            H264ReferencePicture[] past = [new(first, 0, new(0, 0)), new(second, 1, new(2, 2))];
            H264ReferencePicture[] future = [past[1], past[0]];
            if (captured)
            {
                picture.CaptureReferences(0, past, future);
                picture.CaptureReferences(8, future, past);
            }
            for (int pair = 0; pair < 12; pair += 2)
            {
                picture.Grid.SetFieldPair(pair, field);
                picture.Set8x8Transform(pair, true);
            }

            H264DeblockingContext context = new(picture, captured ? null : past, captured ? null : future);
            Random random = new(581);
            for (int variant = 0; variant < 16; variant++)
            {
                int references = field ? 4 : 2;
                for (int y = 0; y < picture.Height; y += 4)
                {
                    for (int x = 0; x < picture.Width; x += 4)
                    {
                        int index = picture.BlockIndex(0, x, y);
                        bool uniform = variant < 2;
                        int reference = uniform ? 0 : random.Next(references);
                        int delta = uniform ? 0 : random.Next(-4, 5);
                        picture.SetMotion(H264ReferenceList.L0, x, y, 4, 4, reference, 0, delta);
                        picture.SetMotion(H264ReferenceList.L1, x, y, 4, 4, references - 1 - reference, delta, 0);
                        picture.Modes[index] = variant == 0 || (variant >= 2 && random.Next(7) == 0)
                            ? (byte)2 : H264Picture.InterMode;
                        picture.Counts(0)[index] = variant >= 2 && random.Next(9) == 0 ? (byte)1 : (byte)0;
                    }
                }

                VerifyDirection(picture, ref context, 8, 6, field, true);
                VerifyDirection(picture, ref context, 9, 7, field, true);
                VerifyDirection(picture, ref context, 8, field ? 2 : 3, field, false);
                VerifyDirection(picture, ref context, 9, field ? 3 : 8, field, false);
            }
        }

        [Theory]
        [InlineData(false, 0)]
        [InlineData(false, 1)]
        [InlineData(true, 0)]
        [InlineData(true, 1)]
        public void EachBoundaryResolvesItsOwnSliceAndReferenceField(bool field, int parity)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 3, HeightInMapUnits = 1, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            using H264Picture first = new(sequence, allocator, H264SliceKind.I);
            using H264Picture second = new(sequence, allocator, H264SliceKind.I);
            H264ReferencePicture other = new(second, 1, new(2, 2));
            picture.CaptureReferences(0, [new(first, 0, new(0, 0))], []);
            picture.CaptureReferences(2, [other], []);
            picture.CaptureReferences(4, [other], []);
            for (int address = 0; address < 6; address += 2)
            {
                picture.Grid.SetFieldPair(address, field);
            }
            picture.Modes.Fill(H264Picture.InterMode);
            picture.Counts(0).Clear();
            picture.ReferenceIndices(H264ReferenceList.L0).Clear();
            picture.MotionX(H264ReferenceList.L0).Clear();
            picture.MotionY(H264ReferenceList.L0).Clear();
            H264DeblockingContext context = new(picture, null, null);
            Span<byte> strengths = stackalloc byte[16];
            Span<byte> horizontal = stackalloc byte[16];
            context.FillAdaptiveStrengths(2 + parity, parity, -1, 16, parity * 16, field, 4, strengths, horizontal);
            Assert.False(strengths[..4].ContainsAnyExcept((byte)1));
            Assert.False(strengths[4..].ContainsAnyExcept((byte)0));

            context.FillAdaptiveStrengths(4 + parity, 2 + parity, -1, 32, parity * 16, field, 4, strengths, horizontal);
            Assert.False(strengths.ContainsAnyExcept((byte)0));
            if (field)
            {
                picture.ReferenceIndices(H264ReferenceList.L0)[picture.BlockIndex(0, 32, parity * 16)] = 1;
                context.FillAdaptiveStrengths(4 + parity, 2 + parity, -1, 32, parity * 16, field, 4, strengths, horizontal);
                Assert.Equal(1, strengths[0]);
                Assert.Equal(0, strengths[1]);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void StationaryBlocksPreserveEveryExternalStrength(bool field, bool stationaryNeighbour)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture other = new(sequence, allocator, H264SliceKind.I);
            H264ReferencePicture first = new(past, 0, new(0, 1));
            H264ReferencePicture second = new(other, 1, new(2, 3));
            picture.CaptureReferences(0, [second, first], []);
            picture.CaptureReferences(6, [first, second], []);
            for (int pair = 0; pair < 8; pair += 2)
            {
                picture.Grid.SetFieldPair(pair, field);
            }
            for (int address = 0; address < 8; address++)
            {
                (int x, int y) = picture.Grid.Position(address);
                if (stationaryNeighbour || address >= 6)
                {
                    picture.MarkStationarySkip(x, y, 1, 0, -1);
                    continue;
                }
                picture.SetMotion(H264ReferenceList.L0, x, y, 16, 16, field ? 2 : 1, 0, 0);
                for (int row = 0; row < 16; row += 4)
                {
                    picture.Modes.Slice(picture.BlockIndex(0, x, y + row), 4).Fill(H264Picture.InterMode);
                }
                picture.Modes[picture.BlockIndex(0, x + 12, y)] = 2;
                picture.Modes[picture.BlockIndex(0, x, y + 12)] = 2;
                picture.Counts(0)[picture.BlockIndex(0, x + 12, y + 4)] = 1;
                picture.Counts(0)[picture.BlockIndex(0, x + 4, y + 12)] = 1;
                picture.MotionX(H264ReferenceList.L0)[picture.BlockIndex(0, x + 12, y + 12)] = 5;
            }

            H264DeblockingContext context = new(picture, null, null);
            VerifyDirection(picture, ref context, 6, 4, field, true);
            VerifyDirection(picture, ref context, 7, 5, field, true);
            VerifyDirection(picture, ref context, 6, field ? 2 : 3, field, false);
            VerifyDirection(picture, ref context, 7, field ? 3 : 6, field, false);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UniformBlockKeepsIndependentMotionAndResidualsOnBothBorders(bool field)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 2, HeightInMapUnits = 2, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.B);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture future = new(sequence, allocator, H264SliceKind.I);
            picture.CaptureReferences(0, [new(past, 0, new(0, 1))], [new(future, 1, new(2, 3))]);
            for (int pair = 0; pair < 8; pair += 2)
            {
                picture.Grid.SetFieldPair(pair, field);
            }
            picture.Modes.Fill(H264Picture.InterMode);
            picture.ReferenceIndices(H264ReferenceList.L0).Clear();
            picture.ReferenceIndices(H264ReferenceList.L1).Clear();
            picture.MotionX(H264ReferenceList.L0).Fill(7);
            picture.MotionY(H264ReferenceList.L1).Fill(-5);
            H264DeblockingContext context = new(picture, null, null);
            int top = field ? 2 : 3;
            Span<byte> strengths = stackalloc byte[32];
            for (int lane = 0; lane < 4; lane++)
            {
                int leftSample = picture.BlockIndex(0, 12, 32 + lane * 4);
                picture.MotionY(H264ReferenceList.L1)[leftSample] = -1;
                picture.Counts(0)[picture.BlockIndex(0, 16 + lane * 4, field ? 12 : 28)] = 1;
                context.FillAdaptiveStrengths(6, 4, top, 16, 32, field, 4, strengths[..16], strengths[16..]);
                for (int segment = 0; segment < 16; segment++)
                {
                    Assert.Equal(segment == lane ? 1 : 0, strengths[segment]);
                    Assert.Equal(segment == lane ? 2 : 0, strengths[16 + segment]);
                }
                picture.MotionY(H264ReferenceList.L1)[leftSample] = -5;
                picture.Counts(0).Clear();
            }
        }

        [Fact]
        public void UniformInteriorWithoutNeighboursStillRejectsMissingReferences()
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 1, HeightInMapUnits = 1, MbAdaptiveFrameField = true };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(64 * 1024), H264SliceKind.P);
            picture.Grid.SetFieldPair(0, false);
            picture.Modes.Fill(H264Picture.InterMode);
            picture.ReferenceIndices(H264ReferenceList.L0).Clear();
            picture.CaptureReferences(0, [], []);
            Assert.Throws<InvalidDataException>(() =>
            {
                H264DeblockingContext context = new(picture, null, null);
                context.FillAdaptiveStrengths(0, -1, -1, 0, 0, false, 4, stackalloc byte[16], stackalloc byte[16]);
            });
        }

        private static void VerifyDirection(H264Picture picture, ref H264DeblockingContext context, int current, int previous, bool field, bool vertical)
        {
            (int x, int y) = picture.Grid.Position(current);
            Span<byte> actual = stackalloc byte[16];
            Span<byte> other = stackalloc byte[16];
            Span<byte> expected = stackalloc byte[16];
            foreach (int step in new[] { 4, 8 })
            {
                foreach (int first in new[] { 0, step })
                {
                    actual.Fill(255);
                    expected.Clear();
                    int neighbour = first == 0 ? previous : -1;
                    if (vertical)
                    {
                        context.FillAdaptiveStrengths(current, neighbour, -1, x, y, field, step, actual, other);
                    }
                    else
                    {
                        context.FillAdaptiveStrengths(current, -1, neighbour, x, y, field, step, other, actual);
                    }
                    for (int edge = first; edge < 16; edge += step)
                    {
                        int prior = edge == 0 ? previous : current;
                        int offset = edge == 0 ? 15 : edge - 1;
                        for (int lane = 0; lane < 4; lane++)
                        {
                            int along = lane * 4;
                            H264NeighbourLocation p = new(prior, vertical ? offset : along, vertical ? along : offset);
                            H264NeighbourLocation q = new(current, vertical ? edge : along, vertical ? along : edge);
                            expected[edge + lane] = (byte)context.AdaptiveStrength(p, q, vertical);
                        }
                    }
                    Assert.Equal(expected.ToArray(), actual.ToArray());
                }
            }
        }
    }
}
