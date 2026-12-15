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
        [InlineData(1, 10)]
        [InlineData(2, 12)]
        [InlineData(3, 14)]
        public void PackedPredictionsUseThePhysicalRowsOfEachPlane(int chroma, int depth)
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
            using H264Picture picture = H264Picture.CreateForCoding(sequence, new MediaBufferAllocator(256 * 1024), H264SliceKind.P);
            byte[] prediction = new byte[picture.MacroblockBytes];
            Random random = new(937);
            for (int address = 0; address < picture.Layout.MacroblockCount; address++)
            {
                if ((address & 1) == 0)
                {
                    picture.Grid.SetFieldPair(address, (address & 2) == 0);
                }
                random.NextBytes(prediction);
                (int x, int y) = picture.Grid.Position(address);
                picture.WriteInterPrediction(x, y, prediction);
                int start = 0;
                for (int plane = 0; plane < picture.PlaneCount; plane++)
                {
                    int width = 16 / picture.HorizontalScale(plane);
                    int height = 16 / picture.VerticalScale(plane);
                    (int column, int first, int step) = picture.Grid.PixelOrigin(address, width, height);
                    int bytes = width * picture.SampleBytes;
                    for (int row = 0; row < height; row++)
                    {
                        int offset = ((first + row * step) * picture.Stride(plane) + column) * picture.SampleBytes;
                        Assert.True(picture.ReadPlane(plane).Slice(offset, bytes).SequenceEqual(prediction.AsSpan(start, bytes)));
                        start += bytes;
                    }
                }
                Assert.Equal(prediction.Length, start);
            }
        }

        [Theory]
        [InlineData(0, 8, 0)]
        [InlineData(1, 8, 2)]
        [InlineData(2, 10, 0)]
        [InlineData(3, 12, 2)]
        public void SpatialSkipBlendsMatchingFieldsWithTheirOwnPictureOrders(int chroma, int depth, int weighting)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 1,
                HeightInMapUnits = 2,
                MbAdaptiveFrameField = true,
                Direct8x8Inference = true,
                ChromaFormat = chroma,
                LumaBitDepth = depth,
                ChromaBitDepth = depth
            };
            H264SliceHeader header = Header(sequence);
            header = header with
            {
                Kind = H264SliceKind.B,
                ActiveReferencesL1 = 1,
                DirectSpatialMotionPrediction = true,
                Picture = header.Picture with { WeightedBiPrediction = weighting }
            };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture future = new(sequence, allocator, H264SliceKind.P);
            using H264Picture actual = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.B);
            using H264Picture expected = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.B);
            H264PictureOrder order = new(2, 7);
            H264AdaptiveReferences views = new(new([new(past, 0, new(0, 1))], [new(future, 1, new(8, 9))]));
            for (int plane = 0; plane < actual.PlaneCount; plane++)
            {
                actual.Plane(plane).Clear();
                expected.Plane(plane).Clear();
                Span<byte> left = past.Plane(plane);
                Span<byte> right = future.Plane(plane);
                for (int i = 0; i < left.Length; i++)
                {
                    bool highByte = actual.SampleBytes == 2 && (i & 1) != 0;
                    left[i] = highByte ? (byte)0 : (byte)(i % 83);
                    right[i] = highByte ? (byte)3 : (byte)(255 - i % 53);
                }
            }
            byte[] scratch = new byte[actual.MacroblockBytes];
            byte[] predicted = new byte[actual.MacroblockBytes];
            for (int address = 0; address < header.Layout.MacroblockCount; address++)
            {
                if ((address & 1) == 0)
                {
                    actual.Grid.SetFieldPair(address, address == 0);
                    expected.Grid.SetFieldPair(address, address == 0);
                    future.Grid.SetFieldPair(address, address != 0);
                }
                (int x, int y) = actual.Grid.Position(address);
                H264MacroblockPredictionContext context = H264MacroblockPredictionContext.Create(actual, x, y);
                H264BidirectionalReferences selected = views.Get(context.Structure);
                H264BidirectionalPrediction.PredictPartition(expected, header, selected, order, x, y,
                    16, 16, new(0, 0, 0), new(0, 0, 0), predicted);
                expected.WriteInterPrediction(x, y, predicted);
                H264DirectPrediction.ReconstructSkip(actual, header, selected, order, x, y, scratch);
                Assert.Equal(H264MacroblockFlags.StationarySkip, actual.MacroblockFlags[address]);
                Assert.False(scratch.AsSpan().ContainsAnyExcept((byte)0));
                for (int plane = 0; plane < actual.PlaneCount; plane++)
                {
                    Assert.True(expected.ReadPlane(plane).SequenceEqual(actual.ReadPlane(plane)));
                }
            }
        }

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
