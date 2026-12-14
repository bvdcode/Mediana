// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpHevcTests
    {
        [Fact]
        public void SignalingKeepsParameterSetsAndRejectsUnsupportedTransmissionModes()
        {
            MediaBufferAllocator allocator = new(4096);
            RtpHevcDepacketizerFactory factory = new();
            RtpPayloadDescription payload = new(96, MediaKind.Video, "h265", 90000, 1,
                "tx-mode=SRST; sprop-max-don-diff=0; sprop-sps=QgGA,QgFQ; sprop-pps=RAGA; sprop-vps=QAGA");
            using IRtpDepacketizer reader = Assert.IsAssignableFrom<IRtpDepacketizer>(factory.Create(payload, 3, allocator));
            Assert.Equal(3, reader.Stream.StreamIndex);
            Assert.Equal(StreamFormats.HevcAnnexBAccessUnit, reader.Stream.Format);
            Assert.Equal(new TimeBase(1, 90000), reader.Stream.TimeBase);
            Assert.Equal(new byte[] { 0, 0, 0, 1, 64, 1, 128, 0, 0, 0, 1, 66, 1, 128,
                0, 0, 0, 1, 66, 1, 80, 0, 0, 0, 1, 68, 1, 128 }, reader.Stream.Configuration.ToArray());
            Assert.Null(factory.Create(payload with { ClockRate = 8000 }, 0, allocator));
            Assert.Null(factory.Create(payload with { Encoding = "H264" }, 0, allocator));
            Assert.Null(factory.Create(payload with { FormatParameters = "tx-mode=MRST" }, 0, allocator));
            Assert.Null(factory.Create(payload with { FormatParameters = "sprop-max-don-diff=3" }, 0, allocator));
            Assert.Throws<InvalidDataException>(() => factory.Create(payload with { FormatParameters = "sprop-sps=RAGA" }, 0, allocator));
            Assert.Throws<InvalidDataException>(() => factory.Create(payload with { FormatParameters = "sprop-vps=***" }, 0, allocator));
        }

        [Fact]
        public void AggregationAndFragmentsPreserveHeadersTimingAndOwnershipAcrossWrap()
        {
            MediaBufferAllocator allocator = new(8192);
            using RtpTrackReceiver receiver = CreateReceiver(allocator);
            receiver.SetOrigin(uint.MaxValue - 49, 65534);
            Push(receiver, 65534, 100, false, [96, 1, 0, 3, 64, 1, 3, 0, 3, 66, 1, 4]);
            Push(receiver, 65535, 100, false, [98, 2, 0x93, 128, 5]);
            Push(receiver, 0, 100, true, [98, 2, 0x53, 6, 7]);
            using MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(first.IsKeyFrame);
            Assert.Equal(150, first.PresentationTime!.Value.Value);
            Push(receiver, 1, 200, true, [2, 1, 128, 8]);
            using MediaPacket second = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.False(second.IsKeyFrame);
            Assert.Equal(new byte[] { 0, 0, 0, 1, 2, 1, 128, 8 }, second.Data.ToArray());
            Assert.Equal(new byte[] { 0, 0, 0, 1, 64, 1, 3, 0, 0, 0, 1, 66, 1, 4, 0, 0, 0, 1, 38, 2, 128, 5, 6, 7 },
                first.Data.ToArray());
            second.Dispose();
            first.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void LostAndMismatchedFragmentsRequireANewBaseLayerRandomAccessPicture()
        {
            MediaBufferAllocator allocator = new(8192);
            using RtpTrackReceiver receiver = CreateReceiver(allocator);
            Push(receiver, 1, 1, true, [38, 1, 128]);
            receiver.Read()!.Dispose();
            Push(receiver, 2, 2, false, [98, 1, 129, 128]);
            Push(receiver, 4, 2, true, [98, 1, 65, 4]);
            Assert.Null(receiver.Read());
            Push(receiver, 5, 3, true, [2, 1, 128]);
            Push(receiver, 6, 4, true, [40, 1, 1]);
            Push(receiver, 7, 5, true, [40, 9, 128]);
            Push(receiver, 8, 6, false, [98, 1, 147, 128]);
            Push(receiver, 9, 6, true, [98, 2, 83, 7]);
            Assert.Null(receiver.Read());
            Push(receiver, 10, 7, true, [42, 1, 128]);
            using MediaPacket recovered = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(recovered.IsKeyFrame);
            Assert.Equal(6, recovered.PresentationTime!.Value.Value);
            Push(receiver, 11, 8, false, [98, 1, 129, 128]);
            receiver.CompleteInput();
            Assert.Null(receiver.Read());
            recovered.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void PaciStripsExtensionsAndRestoresNalAndFragmentHeaders()
        {
            using RtpTrackReceiver receiver = CreateReceiver(new(4096));
            Push(receiver, 1, 0, true, [100, 1, 38, 0x38, 4, 3, 0xc0, 128, 5]);
            using MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(new byte[] { 0, 0, 0, 1, 38, 1, 128, 5 }, first.Data.ToArray());
            Push(receiver, 2, 1, false, [100, 2, 98, 0, 129, 128, 4]);
            Push(receiver, 3, 1, true, [98, 2, 65, 5]);
            using MediaPacket second = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(new byte[] { 0, 0, 0, 1, 2, 2, 128, 4, 5 }, second.Data.ToArray());
        }

        [Theory]
        [InlineData("26")]
        [InlineData("2600FF")]
        [InlineData("60010003260180")]
        [InlineData("60010008260180")]
        [InlineData("600100036201800003260180")]
        [InlineData("6201D380")]
        [InlineData("620193")]
        [InlineData("6201B080")]
        [InlineData("6401261880")]
        [InlineData("6401640080")]
        public void InvalidPayloadCannotPublishAPartialPicture(string hex)
        {
            MediaBufferAllocator allocator = new(8192);
            using RtpTrackReceiver receiver = CreateReceiver(allocator);
            Assert.Throws<InvalidDataException>(() => Push(receiver, 1, 0, true, Convert.FromHexString(hex)));
            Assert.Null(receiver.Read());
            receiver.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static RtpTrackReceiver CreateReceiver(MediaBufferAllocator allocator) =>
            new(96, new RtpHevcDepacketizerFactory().Create(new(96, MediaKind.Video, "H265", 90000, 1), 2, allocator)!);

        private static void Push(RtpTrackReceiver receiver, ushort sequence, uint timestamp, bool marker, byte[] data)
        {
            Assert.True(receiver.Push(new(96, marker, sequence, timestamp, 42, data)));
            Array.Clear(data);
        }
    }
}
