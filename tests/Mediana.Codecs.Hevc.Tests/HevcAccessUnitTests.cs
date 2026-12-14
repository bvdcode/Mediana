// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcAccessUnitTests
    {
        [Theory]
        [InlineData("main8", false)]
        [InlineData("main10", true)]
        public async Task ParameterSetsCanArriveBeforeOrInsideTheFirstAccessUnit(string name, bool inBand)
        {
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", name + ".mp4")));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcDecoderConfiguration record = HevcDecoderConfiguration.Read(reader.Streams[0].Configuration);
            using MemoryStream parameters = new();
            foreach (HevcNalArray array in record.Arrays.Where(array => array.Type is 32 or 33 or 34))
            {
                foreach (ReadOnlyMemory<byte> nal in array.Units)
                {
                    parameters.Write([0, 0, 0, 1]);
                    parameters.Write(nal.Span);
                }
            }
            EncodedStreamInfo stream = new(2, MediaKind.Video, "hevc", StreamFormats.HevcAnnexBAccessUnit,
                new(1, 90000), inBand ? [] : parameters.ToArray());
            HevcDecoderFactory factory = new();
            Assert.Null(factory.GetUnsupportedReason(stream));
            StreamMetadata? metadata = new HevcStreamMetadataReader().Read(stream);
            if (inBand)
            {
                Assert.Null(metadata);
            }
            else
            {
                Assert.IsType<VideoStreamMetadata>(metadata);
            }

            using MediaPacket first = await reader.ReadPacketAtAsync(0, 0);
            using MemoryStream picture = new();
            if (inBand)
            {
                parameters.WriteTo(picture);
            }
            foreach (NalPayload unit in NalPayload.ReadLengthPrefixed(first.Data, record.LengthSize))
            {
                if (unit.Type is not (32 or 33 or 34))
                {
                    picture.Write([0, 0, 1]);
                    picture.Write(unit.Encoded.Span);
                }
            }
            using WritableMediaBuffer writable = allocator.Allocate((int)picture.Length);
            picture.ToArray().CopyTo(writable.Span);
            using MediaBuffer buffer = writable.Publish();
            MediaTimestamp timestamp = new(2345, stream.TimeBase);
            using MediaPacket packet = new(stream.StreamIndex, buffer, timestamp, isKeyFrame: false);
            Assert.True(factory.CreateRandomAccessInspector(stream).IsRandomAccess(packet));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            using IMediaCodec<MediaPacket, VideoFrame> original = factory.Create(reader.Streams[0], allocator);
            Assert.Equal(CodecInputStatus.Accepted, original.TrySend(first));
            original.CompleteInput();
            using VideoFrame expected = original.Receive().Value;
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                decoder.CompleteInput();
                using VideoFrame frame = decoder.Receive().Value;
                Assert.Equal(timestamp, frame.Timestamp);
                Assert.True(expected.Data.Span.SequenceEqual(frame.Data.Span));
                Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
                decoder.Reset();
            }
            if (inBand)
            {
                using MediaBuffer slices = buffer.Slice((int)parameters.Length, (int)(picture.Length - parameters.Length));
                using MediaPacket irap = new(stream.StreamIndex, slices, timestamp, isKeyFrame: false);
                VerifyPictureReset(Assert.IsType<HevcDecoder>(decoder), packet, irap, expected);
            }
        }

        private static void VerifyPictureReset(HevcDecoder decoder, MediaPacket configured, MediaPacket irap, VideoFrame expected)
        {
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(configured));
            decoder.ResetPictures();
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Assert.True(decoder.PrepareRestart(irap, default));
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(irap));
            decoder.CompleteInput();
            using VideoFrame restarted = decoder.Receive().Value;
            Assert.True(expected.Data.Span.SequenceEqual(restarted.Data.Span));
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);

            decoder.Reset();
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(irap));
        }

        [Fact]
        public void ConfigurationMustNotContainCodedSlices()
        {
            EncodedStreamInfo stream = new(0, MediaKind.Video, "hevc", StreamFormats.HevcAnnexBAccessUnit,
                new(1, 90000), [0, 0, 1, 0x26, 1, 0x80]);
            Assert.Throws<InvalidDataException>(() => new HevcDecoderFactory().GetUnsupportedReason(stream));
        }
    }
}
