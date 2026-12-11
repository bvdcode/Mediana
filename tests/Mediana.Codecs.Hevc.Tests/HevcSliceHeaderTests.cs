// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;
using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcSliceHeaderTests
    {
        [Theory]
        [InlineData("main8", 12)]
        [InlineData("main10", 12)]
        [InlineData("weighted8", 24)]
        [InlineData("weighted10", 24)]
        public async Task IndependentMainAndMain10HeadersMatchReferenceListsWeightsAndEntropyOffsets(string name, int slices)
        {
            Assert.Equal(slices, await HevcSliceHeaderTestInput.VerifyAsync(Path.Combine(AppContext.BaseDirectory, "Data"), name));
        }

        [Fact]
        public void ReservedSliceFlagsPreserveTheEntropyOffset()
        {
            NalPayload sequenceNal = new(Convert.FromHexString("42010101600000030080000003000003005aa00d080f1652e4b48bd007708041"));
            SequenceParameters sequence = SequenceParameters.Read(sequenceNal, 1_000_000);
            PictureParameters picture = PictureParameters.Read(new(Convert.FromHexString("4401ce7180d9a0")),
                new Dictionary<int, SequenceParameters> { [sequence.Id] = sequence });
            byte[] sliceBytes = new byte[265];
            Convert.FromHexString("2801bfdc200101").CopyTo(sliceBytes, 0);
            sliceBytes.AsSpan(7, 256).Fill(0xff);
            sliceBytes[263] = 0x80;
            sliceBytes[264] = 0xf9;

            HevcSliceHeader slice = HevcSliceHeader.Read(new(sliceBytes), new Dictionary<int, PictureParameters> { [picture.Id] = picture });

            Assert.Equal(HevcSliceType.I, slice.Type);
            Assert.Equal(264, slice.EntropyDataOffset);
        }

        [Fact]
        public async Task DependentSegmentInheritsSliceParametersAndKeepsItsOwnEntryPoints()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "slices8.mp4");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            ReadOnlyMemory<byte> configurationBytes = reader.Streams[0].Configuration;
            HevcDecoderConfiguration record = HevcDecoderConfiguration.Read(configurationBytes);
            HevcDecoderOptions options = new();
            HevcNalArray pictureArray = Assert.Single(record.Arrays, array => array.Type == 34);
            byte[] parameters = Assert.Single(pictureArray.Units).ToArray();
            parameters[2] |= 0x20;
            HevcConfiguration configuration = HevcConfiguration.Read(configurationBytes, options).WithParameter(new(parameters), options);
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            NalPayload firstUnit = NalPayload.ReadLengthPrefixed(packet.Data, configuration.LengthSize).First(nal => nal.Type == 20);
            HevcSliceHeader first = HevcSliceHeader.Read(firstUnit, configuration.Pictures);

            // CTB 8 of a 4×4 grid, with one two-byte WPP entry point.
            NalPayload dependentUnit = new(new byte[] { 0x28, 0x01, 0x38, 0x5c, 0x38, 0x80, 0x58, 0x80 });
            Assert.Throws<InvalidDataException>(() => HevcSliceHeader.Read(dependentUnit, configuration.Pictures));
            HevcSliceHeader dependent = HevcSliceHeader.Read(dependentUnit, configuration.Pictures, first);
            PicturePartitions partitions = HevcSliceHeaders.Partition([first, dependent]);

            Assert.True(dependent.IsDependent);
            Assert.Equal(8, dependent.StartCtbAddress);
            Assert.Equal(first.Qp, dependent.Qp);
            Assert.Equal(first.SaoLuma, dependent.SaoLuma);
            Assert.Same(first.References, dependent.References);
            Assert.Equal(4, dependent.EntropyDataOffset);
            Assert.Equal(new byte[] { 0x38, 0x80 }, dependent.EntropySubstreams[0].ToArray());
            Assert.Equal(new byte[] { 0x58, 0x80 }, dependent.EntropySubstreams[1].ToArray());
            Assert.Same(first, partitions.SliceAt(0, 128));
            Assert.True(partitions.SamePredictionRegion(0, 127, 0, 128));
        }
    }
}
