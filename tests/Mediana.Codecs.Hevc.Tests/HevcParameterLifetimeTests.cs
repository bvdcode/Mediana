// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcParameterLifetimeTests
    {
        [Theory]
        [InlineData("4201010160000003000003000003000003003fa00d080f1fe5979246d871792493f9e7f3cbffffff3f9fcfcfe7683360",
            "4401c190958117c6dfffffff", false)]
        [InlineData("42010101600000030080000003000003005aa00d080f1652e4b48bd00770804380",
            "4401ce7180d9ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffe0", true)]
        public void CompatibleModeReadsReservedVersionOneParameterExtensions(string sequenceHex, string pictureHex, bool legacySequence)
        {
            NalPayload sequenceNal = new(Convert.FromHexString(sequenceHex));
            NalPayload pictureNal = new(Convert.FromHexString(pictureHex));
            SequenceParameters sequence = SequenceParameters.Read(sequenceNal, 1_000_000, MediaValidationMode.Compatible);
            Assert.Equal(legacySequence ? HevcCompatibilityNotice.VersionOneParameterExtensions : HevcCompatibilityNotice.None,
                sequence.CompatibilityNotices);
            if (legacySequence)
            {
                Assert.Throws<InvalidDataException>(() => SequenceParameters.Read(sequenceNal, 1_000_000));
            }

            Dictionary<int, SequenceParameters> sequences = new() { [sequence.Id] = sequence };
            Assert.Throws<UnsupportedHevcFeatureException>(() => PictureParameters.Read(pictureNal, sequences));
            PictureParameters picture = PictureParameters.Read(pictureNal, sequences, MediaValidationMode.Compatible);
            Assert.Equal(HevcCompatibilityNotice.VersionOneParameterExtensions, picture.CompatibilityNotices);
            Assert.False(picture.CrossComponentPrediction);
            Assert.Empty(picture.ChromaQpOffsets);
            Assert.Equal(2, picture.Log2MaxTransformSkipSize);
        }

        [Fact]
        public void CompatibleModeRejectsModernScreenContentAndMissingExtensionStopBit()
        {
            NalPayload sequenceNal = new(Convert.FromHexString(
                "4201010160000003000003000003000003003fa00d080f1fe5979246d871792493f9e7f3cbffffff3f9fcfcfe7683360"));
            SequenceParameters sequence = SequenceParameters.Read(sequenceNal, 1_000_000);
            Dictionary<int, SequenceParameters> sequences = new() { [sequence.Id] = sequence };
            NalPayload screenContent = new(Convert.FromHexString("4401c19095811446dfffffff"));
            NalPayload missingStopBit = new(Convert.FromHexString("4401c190958117c6dfffff00"));
            Assert.Throws<UnsupportedHevcFeatureException>(() => PictureParameters.Read(screenContent, sequences, MediaValidationMode.Compatible));
            Assert.Throws<InvalidDataException>(() => PictureParameters.Read(missingStopBit, sequences, MediaValidationMode.Compatible));
        }

        [Fact]
        public async Task OtherLayersLeaveLengthPrefixedBaseParametersIntactAndCountTowardsPacketLimits()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "main8.mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            ReadOnlyMemory<byte> original = reader.Streams[0].Configuration;
            HevcDecoderConfiguration record = HevcDecoderConfiguration.Read(original);
            using MemoryStream layered = new();
            layered.Write(original.Span[..(HevcDecoderConfiguration.HeaderBytes - 1)]);
            layered.WriteByte(2);
            WriteParameterArray(layered, Assert.Single(record.Arrays, array => array.Type == 33));
            WriteParameterArray(layered, Assert.Single(record.Arrays, array => array.Type == 34));
            HevcDecoderOptions options = new();
            HevcConfiguration configuration = HevcConfiguration.Read(layered.ToArray(), options);
            Assert.Single(configuration.Sequences);
            PictureParameters picture = Assert.Single(configuration.Pictures.Values);

            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            Assert.Equal(4, configuration.LengthSize);
            byte[] codedLayer = [0, 0, 0, 3, 0x26, 9, 0x80];
            byte[] packetBytes = new byte[packet.Data.Length + codedLayer.Length];
            packet.Data.Span.CopyTo(packetBytes);
            codedLayer.CopyTo(packetBytes, packet.Data.Length);
            HevcAccessUnit unit = HevcAccessUnitReader.Read(packetBytes, configuration, options, default);

            Assert.True(unit.ContainsOtherLayerPicture);
            Assert.Same(picture, Assert.Single(unit.Slices).Picture);
            int originalCount = NalPayload.ReadLengthPrefixed(packet.Data, configuration.LengthSize).Count;
            Assert.Throws<NotSupportedException>(() => HevcAccessUnitReader.Read(packetBytes, configuration,
                options with { MaxNalsPerPacket = originalCount }, default));
        }

        private static void WriteParameterArray(MemoryStream target, HevcNalArray array)
        {
            byte[] baseLayer = Assert.Single(array.Units).ToArray();
            Span<byte> length = stackalloc byte[2];
            target.WriteByte((byte)array.Type);
            target.WriteByte(0);
            target.WriteByte(2);
            BinaryPrimitives.WriteUInt16BigEndian(length, checked((ushort)baseLayer.Length));
            target.Write(length);
            target.Write(baseLayer);
            target.Write(length);
            baseLayer[1] |= 8;
            target.Write(baseLayer);
        }

        [Fact]
        public async Task SlicesCannotDisagreeAboutPriorPictureOutput()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "slices8.mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcConfiguration configuration = HevcConfiguration.Read(reader.Streams[0].Configuration, new());
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            NalPayload[] units = NalPayload.ReadLengthPrefixed(packet.Data, configuration.LengthSize)
                .Where(nal => nal.Type is >= 16 and <= 21).ToArray();
            Assert.Equal(2, units.Length);
            HevcSliceHeader first = HevcSliceHeader.Read(units[0], configuration.Pictures);
            byte[] changed = units[1].Encoded.ToArray();
            changed[2] ^= 0x40;
            HevcSliceHeader second = HevcSliceHeader.Read(new(changed), configuration.Pictures);
            Assert.NotEqual(first.NoOutputOfPriorPictures, second.NoOutputOfPriorPictures);
            Assert.Throws<InvalidDataException>(() => HevcSliceHeaders.Partition([first, second]));
        }

        [Fact]
        public async Task ReplacingASequenceRebindsPictureParametersWithoutChangingTheInitialConfiguration()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "main8.mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcDecoderOptions options = new();
            HevcConfiguration initial = HevcConfiguration.Read(reader.Streams[0].Configuration, options);
            HevcDecoderConfiguration record = HevcDecoderConfiguration.Read(reader.Streams[0].Configuration);
            ReadOnlyMemory<byte> sequenceBytes = record.Arrays.Single(array => array.Type == 33).Units[0];
            HevcConfiguration updated = initial.WithParameter(new(sequenceBytes), options);
            PictureParameters originalPicture = Assert.Single(initial.Pictures.Values);
            PictureParameters updatedPicture = Assert.Single(updated.Pictures.Values);
            Assert.NotSame(originalPicture.Sequence, updatedPicture.Sequence);
            Assert.Same(Assert.Single(updated.Sequences.Values), updatedPicture.Sequence);
            Assert.Same(Assert.Single(initial.Sequences.Values), originalPicture.Sequence);
            Assert.Throws<NotSupportedException>(() => initial.WithParameter(new(sequenceBytes), new() { MaxConfigurationBytes = sequenceBytes.Length - 1 }));
        }

        [Fact]
        public async Task FailedPictureAllocationReleasesDecoderStorageAndRequiresReset()
        {
            MediaBufferAllocator inputAllocator = new(1024 * 1024), decoderAllocator = new(1);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "main10.mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, inputAllocator);
            HevcDecoderFactory factory = new();
            Assert.Null(factory.GetUnsupportedReason(reader.Streams[0]));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(reader.Streams[0], decoderAllocator);
            using MediaPacket packet = await reader.ReadPacketAtAsync(0, 0);
            Assert.Throws<MediaMemoryLimitException>(() => decoder.TrySend(packet));
            Assert.Equal(0, decoderAllocator.AllocatedBytes);
            Assert.Throws<InvalidOperationException>(() => decoder.Receive());
            decoder.Reset();
            Assert.Throws<MediaMemoryLimitException>(() => decoder.TrySend(packet));
            decoder.Dispose();
            Assert.Equal(0, decoderAllocator.AllocatedBytes);
        }
    }
}
