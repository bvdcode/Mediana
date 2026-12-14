// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264AdaptiveSkipTests
    {
        [Theory]
        [InlineData(0, 8)]
        [InlineData(1, 8)]
        [InlineData(2, 8)]
        [InlineData(3, 8)]
        [InlineData(1, 10)]
        [InlineData(2, 12)]
        [InlineData(3, 14)]
        public void StationarySkipCopiesOnlyMatchingRowsForBothMembersOfEveryPair(int chroma, int depth)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 3,
                HeightInMapUnits = 2,
                MbAdaptiveFrameField = true,
                ChromaFormat = chroma,
                LumaBitDepth = depth,
                ChromaBitDepth = depth
            };
            MediaBufferAllocator allocator = new(512 * 1024);
            using H264Picture reference = new(sequence, allocator, H264SliceKind.I);
            using H264Picture actual = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.P);
            using H264Picture expected = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.P);
            H264SliceHeader header = Header(sequence);
            H264ReferencePicture frame = new(reference, 0, new(0, 1));
            H264AdaptiveReferences views = new(new([frame], []));
            Assert.Null(H264InterPrediction.FindStationaryReference(actual, header, [frame]));
            Random random = new(195);
            for (int plane = 0; plane < reference.PlaneCount; plane++)
            {
                random.NextBytes(reference.Plane(plane));
                actual.Plane(plane).Clear();
                expected.Plane(plane).Clear();
            }

            byte[] scratch = new byte[actual.MacroblockBytes];
            byte[] predicted = new byte[actual.MacroblockBytes];
            for (int address = 0; address < header.Layout.MacroblockCount; address++)
            {
                if ((address & 1) == 0)
                {
                    bool field = (address & 2) != 0;
                    actual.Grid.SetFieldPair(address, field);
                    expected.Grid.SetFieldPair(address, field);
                }
                (int x, int y) = actual.Grid.Position(address);
                H264MacroblockPredictionContext context = H264MacroblockPredictionContext.Create(actual, x, y);
                IReadOnlyList<H264ReferencePicture?> selected = views.Get(context.Structure).L0;
                H264InterPrediction.PredictSkip(expected, header, selected, x, y, predicted);
                expected.WriteInterPrediction(x, y, predicted);
                H264InterPrediction.ReconstructSkip(actual, header, selected, x, y, scratch);
                Assert.Equal(H264MacroblockFlags.StationarySkip, actual.MacroblockFlags[address]);
                Assert.False(scratch.AsSpan().ContainsAnyExcept((byte)0));
                Assert.True(expected.Modes.SequenceEqual(actual.Modes));
                Assert.True(expected.ReferenceIndices(H264ReferenceList.L0).SequenceEqual(actual.ReferenceIndices(H264ReferenceList.L0)));
                for (int plane = 0; plane < actual.PlaneCount; plane++)
                {
                    Assert.True(expected.ReadPlane(plane).SequenceEqual(actual.ReadPlane(plane)));
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WeightedOrOppositeFieldPredictionStillUsesTheSelectedView(bool weighted)
        {
            H264SequenceParameterSet sequence = new() { WidthInMbs = 1, HeightInMapUnits = 1, MbAdaptiveFrameField = true };
            MediaBufferAllocator allocator = new(65536);
            using H264Picture reference = new(sequence, allocator, H264SliceKind.I);
            using H264Picture actual = new(sequence, allocator, H264SliceKind.P);
            H264ReferencePicture frame = new(reference, 0, new(0, 1));
            H264SliceHeader header = Header(sequence);
            H264ReferencePicture selected = frame.GetField(H264PictureStructure.BottomField);
            if (weighted)
            {
                header = header with { Weights = new(0, 0, [new(1, 7, 1, 0, 1, 0)]) };
                selected = frame.GetField(H264PictureStructure.TopField);
            }
            actual.Grid.SetFieldPair(0, true);
            for (int row = 0; row < reference.Height; row++)
            {
                reference.Plane(0).Slice(row * reference.Width, reference.Width).Fill((byte)(20 + row % 2));
            }
            H264InterPrediction.ReconstructSkip(actual, header, [selected], 0, 0, new byte[actual.MacroblockBytes]);
            Assert.Equal(H264MacroblockFlags.None, actual.MacroblockFlags[0]);
            Assert.Equal(weighted ? 27 : 21, actual.Plane(0)[0]);
        }

        private static H264SliceHeader Header(H264SequenceParameterSet sequence) => new(sequence,
            new H264PictureParameterSet(0, 0, false, false, 26, 0, 0, true, false, false, false, 1, 1, false, 0))
        {
            Kind = H264SliceKind.P,
            ActiveReferencesL0 = 1
        };
    }
}
