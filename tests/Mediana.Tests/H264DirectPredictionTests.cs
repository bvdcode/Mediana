// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using System.Runtime.InteropServices;

namespace Mediana.Tests
{
    public class H264DirectPredictionTests
    {
        [Fact]
        public void DirectRegionsPreserveEveryPixelAndBothMotionLists() => H264DirectRegionTestInput.Verify();

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SpatialDirectSelectsOneNeighbourForBothLists(bool adaptive, bool field)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 3,
                HeightInMapUnits = 4,
                FrameMbsOnly = !adaptive,
                MbAdaptiveFrameField = adaptive
            };
            using H264Picture picture = new(sequence, new MediaBufferAllocator(256 * 1024), H264SliceKind.B);
            if (adaptive)
            {
                for (int address = 0; address <= 8; address += 2)
                {
                    picture.Grid.SetFieldPair(address, address == 8 && field);
                }
            }
            picture.Modes.Fill(byte.MaxValue);
            picture.SetMotion(H264ReferenceList.L0, 32, 28, 4, 4, -1, 0, 0);
            picture.SetMotion(H264ReferenceList.L1, 32, 28, 4, 4, 2, 11, -9);
            picture.SetMotion(H264ReferenceList.L0, 12, 28, 4, 4, 1, 7, 13);
            picture.SetMotion(H264ReferenceList.L1, 12, 28, 4, 4, -1, 0, 0);

            H264DirectMotion direct = H264MotionPrediction.SpatialDirect(picture, 16, 32);
            Assert.Equal(H264PartitionMotion.None, direct.L0);
            Assert.Equal(new H264PartitionMotion(field ? 4 : 2, 11, field ? -4 : -9), direct.L1);

            picture.Modes[picture.BlockIndex(0, 32, 28)] = byte.MaxValue;
            direct = H264MotionPrediction.SpatialDirect(picture, 16, 32);
            Assert.Equal(new H264PartitionMotion(field ? 2 : 1, 7, field ? 6 : 13), direct.L0);
            Assert.Equal(H264PartitionMotion.None, direct.L1);
        }

        [Theory]
        [InlineData(8, 8)]
        [InlineData(8, 16)]
        [InlineData(16, 16)]
        [InlineData(24, 8)]
        [InlineData(48, 16)]
        public void StationaryPredictionBlendsVisibleColumnsAtEveryImplicitWeight(int width, int height)
        {
            int stride = width + 5;
            int length = (height - 1) * stride + width;
            byte[] past = new byte[length];
            byte[] future = new byte[length];
            byte[] result = new byte[length];
            for (int index = 0; index < length; index++)
            {
                past[index] = (byte)(index * 73 + 17);
                future[index] = (byte)(255 - past[index]);
            }
            for (int weight = 0; weight <= 64; weight++)
            {
                Array.Fill(result, (byte)91);
                H264StationaryBiPrediction.BlendRows(past, future, result, stride, width, height, weight);
                for (int index = 0; index < length; index++)
                {
                    int expected = index % stride < width
                        ? (past[index] * (64 - weight) + future[index] * weight + 32) >> 6 : 91;
                    Assert.Equal((byte)expected, result[index]);
                }
            }
        }

        [Theory]
        [InlineData(9, 0)]
        [InlineData(10, 1)]
        [InlineData(12, 2)]
        [InlineData(14, 3)]
        public void WideStationaryStripsPreservePlaneOffsetsAndRounding(int depth, int chroma)
        {
            H264SequenceParameterSet sequence = Sequence(true) with
            {
                LumaBitDepth = depth,
                ChromaBitDepth = depth,
                ChromaFormat = chroma
            };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture future = new(sequence, allocator, H264SliceKind.P);
            using H264Picture target = new(sequence, allocator, H264SliceKind.B);
            int maximum = (1 << depth) - 1;
            Random random = new(39271);
            for (int plane = 0; plane < target.PlaneCount; plane++)
            {
                Span<ushort> left = MemoryMarshal.Cast<byte, ushort>(past.Plane(plane));
                Span<ushort> right = MemoryMarshal.Cast<byte, ushort>(future.Plane(plane));
                for (int index = 0; index < left.Length; index++)
                {
                    left[index] = (ushort)random.Next(maximum + 1);
                    right[index] = (ushort)random.Next(maximum + 1);
                }
            }
            for (int weight = -1; weight <= 64; weight++)
            {
                for (int plane = 0; plane < target.PlaneCount; plane++)
                {
                    target.Plane(plane).Fill(255);
                }
                H264StationaryBiPrediction.WriteStrip(target, 16, 16, 2, past, weight == -1 ? null : future, Math.Max(weight, 0));
                for (int plane = 0; plane < target.PlaneCount; plane++)
                {
                    int stride = target.Stride(plane);
                    int top = 16 / target.VerticalScale(plane);
                    int start = 16 / target.HorizontalScale(plane);
                    ReadOnlySpan<ushort> left = MemoryMarshal.Cast<byte, ushort>(past.ReadPlane(plane));
                    ReadOnlySpan<ushort> right = MemoryMarshal.Cast<byte, ushort>(future.ReadPlane(plane));
                    ReadOnlySpan<ushort> actual = MemoryMarshal.Cast<byte, ushort>(target.ReadPlane(plane));
                    for (int index = 0; index < actual.Length; index++)
                    {
                        int row = index / stride;
                        int expected = ushort.MaxValue;
                        if (row >= top && row < top * 2 && index % stride >= start)
                        {
                            expected = weight < 0 ? left[index] : (left[index] * (64 - weight) + right[index] * weight + 32) >> 6;
                        }
                        Assert.Equal((ushort)expected, actual[index]);
                    }
                }
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void TemporalDirectMapsColocatedL0OrL1ToTheFirstCurrentReference(bool bidirectional, bool inference)
        {
            H264SequenceParameterSet sequence = Sequence(inference);
            MediaBufferAllocator allocator = new(32768);
            using H264Picture target = new(sequence, allocator, H264SliceKind.B);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture other = new(sequence, allocator, H264SliceKind.I);
            using H264Picture future = new(sequence, allocator, bidirectional ? H264SliceKind.B : H264SliceKind.P);
            H264ReferencePicture pastReference = new(past, 0, new H264PictureOrder(0, 0));
            H264ReferencePicture otherReference = new(other, 1, new H264PictureOrder(-2, -2));
            H264ReferencePicture futureReference = new(future, 2, new H264PictureOrder(8, 8));
            H264ReferenceList list = bidirectional ? H264ReferenceList.L1 : H264ReferenceList.L0;
            future.SetMotion(list, 0, 0, 48, 48, 1, 12, -8);
            future.CaptureReferences(0, bidirectional ? [] : [otherReference, pastReference], bidirectional ? [otherReference, pastReference] : []);
            H264SliceHeader header = Header(sequence);
            H264BidirectionalReferences references = new([otherReference, pastReference, pastReference], [futureReference]);
            Span<byte> prediction = stackalloc byte[384];
            H264DirectPrediction.Predict(target, header, references, new H264PictureOrder(2, 2), 16, 16, prediction);
            Assert.Equal(new H264MotionSample(true, 1, 3, -2), target.MotionAt(H264ReferenceList.L0, 16, 16));
            Assert.Equal(new H264MotionSample(true, 0, -9, 6), target.MotionAt(H264ReferenceList.L1, 20, 20));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SpatialDirectUsesNeighbourMinimumAndColocatedZeroForReferenceZero(bool longTerm)
        {
            H264SequenceParameterSet sequence = Sequence(true);
            MediaBufferAllocator allocator = new(32768);
            using H264Picture target = new(sequence, allocator, H264SliceKind.B);
            using H264Picture past = new(sequence, allocator, H264SliceKind.I);
            using H264Picture future = new(sequence, allocator, H264SliceKind.P);
            future.SetMotion(H264ReferenceList.L0, 0, 0, 48, 48, 0, 1, -1);
            foreach ((int x, int y) in new[] { (12, 16), (16, 12), (32, 12) })
            {
                target.SetMotion(H264ReferenceList.L0, x, y, 4, 4, 1, 12, 8);
                target.SetMotion(H264ReferenceList.L1, x, y, 4, 4, 0, -8, 4);
            }
            H264SliceHeader header = Header(sequence) with { DirectSpatialMotionPrediction = true };
            H264ReferencePicture pastReference = new(past, 0, new H264PictureOrder(0, 0));
            H264ReferencePicture futureReference = new(future, 1, new H264PictureOrder(8, 8), longTerm ? 0 : null);
            Span<byte> prediction = stackalloc byte[384];
            H264DirectPrediction.Predict(target, header, new([pastReference, pastReference], [futureReference]), new(2, 2), 16, 16, prediction);
            Assert.Equal(new H264MotionSample(true, 1, 12, 8), target.MotionAt(H264ReferenceList.L0, 16, 16));
            Assert.Equal(new H264MotionSample(true, 0, longTerm ? -8 : 0, longTerm ? 4 : 0), target.MotionAt(H264ReferenceList.L1, 16, 16));
        }

        [Fact]
        public void TemporalDirectRejectsMissingReferenceIdentity()
        {
            H264SequenceParameterSet sequence = Sequence(true);
            MediaBufferAllocator allocator = new(32768);
            using H264Picture target = new(sequence, allocator, H264SliceKind.B);
            using H264Picture future = new(sequence, allocator, H264SliceKind.P);
            future.SetMotion(H264ReferenceList.L0, 0, 0, 48, 48, 0, 12, -8);
            H264ReferencePicture reference = new(future, 0, new H264PictureOrder(8, 8));
            Assert.Throws<InvalidDataException>(() => H264DirectPrediction.Predict(target, Header(sequence), new([reference], [reference]), new(2, 2), 16, 16, new byte[384]));
        }

        private static H264SequenceParameterSet Sequence(bool inference) => new()
        {
            WidthInMbs = 3,
            HeightInMapUnits = 3,
            FrameMbsOnly = true,
            Direct8x8Inference = inference
        };

        private static H264SliceHeader Header(H264SequenceParameterSet sequence) => new(sequence,
            new H264PictureParameterSet(0, 0, false, false, 26, 0, 0, true, false, false, false, 2, 1, false, 0))
        { Kind = H264SliceKind.B, ActiveReferencesL0 = 2, ActiveReferencesL1 = 1 };
    }
}
