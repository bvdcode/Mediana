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

                VerifyDirection(ref context, 8, 6, field, true);
                VerifyDirection(ref context, 9, 7, field, true);
                VerifyDirection(ref context, 8, field ? 2 : 3, field, false);
                VerifyDirection(ref context, 9, field ? 3 : 8, field, false);
            }
        }

        private static void VerifyDirection(ref H264DeblockingContext context, int current, int previous, bool field, bool vertical)
        {
            Span<byte> actual = stackalloc byte[16];
            Span<byte> expected = stackalloc byte[16];
            foreach (int step in new[] { 4, 8 })
            {
                foreach (int first in new[] { 0, step })
                {
                    actual.Fill(255);
                    expected.Clear();
                    context.FillAdaptiveStrengths(current, previous, field, vertical, first, step, actual);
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
