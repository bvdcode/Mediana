// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Tests;

namespace Mediana.Codecs.Av1.Tests
{
    public class Av1ScalabilityTests
    {
        [Theory]
        [InlineData(0, false, 1)]
        [InlineData(0, true, 2)]
        [InlineData(1, true, 1)]
        [InlineData(2, true, 1)]
        public void FactoryPublishesSelectedLayersWithThePacketTime(int operatingPoint, bool allLayers, int count)
        {
            (byte[] sequence, byte[] key) = ReadLayeredKey();
            byte[] temporalUnit = [.. Obu(1, sequence), .. Obu(6, key, 0), .. Obu(6, key, 0x28)];
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            MediaBufferAllocator input = new(1024 * 1024);
            EncodedStreamInfo stream = Stream();
            Av1DecoderFactory factory = new(new() { OperatingPointIndex = operatingPoint, OutputAllSpatialLayers = allLayers });
            using MediaPacket packet = Packet(temporalUnit, input);
            Assert.True(factory.CreateRandomAccessInspector(stream).IsRandomAccess(packet));
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator))
            {
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                Assert.Equal(CodecInputStatus.OutputRequired, decoder.TrySend(packet));
                for (int index = 0; index < count; index++)
                {
                    using VideoFrame frame = decoder.Receive().Value;
                    Assert.Equal(packet.PresentationTime, frame.Timestamp);
                    Assert.Equal(packet.Duration, frame.Duration);
                }
                Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                decoder.CompleteInput();
                for (int index = 0; index < count; index++) { decoder.Receive().Value.Dispose(); }
                Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
                decoder.Reset();
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                decoder.Reset();
                Assert.Equal(0, allocator.AllocatedBytes);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void SkippedUnitsPreserveTheSequenceAndTheInspectorUsesTheFirstSelectedFrame()
        {
            (byte[] sequence, byte[] key) = ReadLayeredKey();
            MediaBufferAllocator input = new(1024 * 1024);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            EncodedStreamInfo stream = Stream();
            Av1DecoderFactory factory = new(new() { OperatingPointIndex = 2 });
            byte[] excluded = [.. Obu(1, sequence), .. Obu(6, [], 0)];
            byte[] included = Obu(6, key, 0x28);
            using MediaPacket skipped = Packet(excluded, input);
            using MediaPacket selected = Packet(included, input);
            using MediaPacket both = Packet([.. excluded, .. included], input);
            IRandomAccessInspector inspector = factory.CreateRandomAccessInspector(stream);
            Assert.False(inspector.IsRandomAccess(skipped));
            Assert.True(inspector.IsRandomAccess(both));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = factory.Create(stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(skipped));
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(selected));
            using VideoFrame frame = decoder.Receive().Value;
            Assert.Equal(selected.PresentationTime, frame.Timestamp);
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
        }

        private static (byte[] Sequence, byte[] Key) ReadLayeredKey()
        {
            byte[] encoded = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "interRepeat.obu"));
            Av1ObuReader reader = new(Av1PictureSequenceTestInput.Packets(encoded)[0].Span);
            byte[]? sequence = null;
            while (reader.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                if (type == 1) { sequence = WithOperatingPoints(payload); }
                if (type == 6 && sequence is not null) { return (sequence, payload.ToArray()); }
            }
            throw new InvalidDataException("The AV1 fixture has no opening frame.");
        }

        private static byte[] WithOperatingPoints(ReadOnlySpan<byte> sequence)
        {
            string bits = string.Concat(sequence.ToArray().Select(value => Convert.ToString(value, 2).PadLeft(8, '0'))).TrimEnd('0');
            Assert.Equal("000000000000", bits[..12]);
            string level = bits[24..29];
            string points = string.Concat(new[] { 0x303, 0x101, 0x202 }.Select(mask => Convert.ToString(mask, 2).PadLeft(12, '0') + level));
            string layered = bits[..7] + "00010" + points + bits[29..];
            byte[] result = new byte[(layered.Length + 7) / 8];
            for (int index = 0; index < layered.Length; index++)
            {
                if (layered[index] == '1') { result[index >> 3] |= (byte)(1 << (7 - (index & 7))); }
            }
            return result;
        }

        private static byte[] Obu(int type, ReadOnlySpan<byte> payload, byte? extension = null)
        {
            List<byte> encoded = [(byte)((type << 3) | (extension.HasValue ? 6 : 2))];
            if (extension is byte value) { encoded.Add(value); }
            int remaining = payload.Length;
            while (remaining >= 128)
            {
                encoded.Add((byte)((remaining & 127) | 128));
                remaining >>= 7;
            }
            encoded.Add((byte)remaining);
            return [.. encoded, .. payload];
        }

        private static EncodedStreamInfo Stream() => new(0, MediaKind.Video, "av1", StreamFormats.Av1, new(1, 24), [0x81, 0, 12, 0]);

        private static MediaPacket Packet(ReadOnlySpan<byte> encoded, MediaBufferAllocator allocator)
        {
            using WritableMediaBuffer write = allocator.Allocate(encoded.Length);
            encoded.CopyTo(write.Span);
            using MediaBuffer buffer = write.Publish();
            return new(0, buffer, new MediaTimestamp(7, new(1, 24)), duration: new MediaDuration(1, new(1, 24)));
        }
    }
}
