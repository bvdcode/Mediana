// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpDepacketizerTests
    {
        [Fact]
        public void PacketViewExcludesContributorsHeaderExtensionAndPadding()
        {
            byte[] data = [
                0xb1, 0xe0, 0xff, 0xff, 0xff, 0xff, 0xfe, 0x50, 0, 0, 0, 42,
                0, 0, 0, 3, 0xbe, 0xde, 0, 1, 11, 22, 33, 44,
                9, 8, 7, 0, 2
            ];
            Assert.True(RtpPacket.TryParse(data, out RtpPacket packet));
            Assert.Equal(96, packet.PayloadType);
            Assert.True(packet.Marker);
            Assert.Equal(ushort.MaxValue, packet.Sequence);
            Assert.Equal(0xfffffe50u, packet.Timestamp);
            Assert.Equal(42u, packet.SynchronizationSource);
            Assert.Equal(new byte[] { 9, 8, 7 }, packet.Payload.ToArray());
            Assert.False(RtpPacket.TryParse(data.AsMemory(0, 20), out _));
            data[^1] = 0;
            Assert.False(RtpPacket.TryParse(data, out _));
        }

        [Fact]
        public void H264CombinesAggregationAndFragmentsAndRecoversAfterLoss()
        {
            MediaBufferAllocator allocator = new(16384);
            IRtpDepacketizer depacketizer = new RtpH264DepacketizerFactory().Create(
                new RtpPayloadDescription(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 4, allocator)!;
            using RtpTrackReceiver receiver = new(96, depacketizer);
            receiver.SetOrigin(uint.MaxValue - 79, 65534);
            Assert.True(receiver.Push(new(96, false, 65534, uint.MaxValue - 79, 42,
                new byte[] { 0x78, 0, 2, 0x67, 17, 0, 2, 0x68, 23 })));
            Assert.True(receiver.Push(new(96, false, 65535, uint.MaxValue - 79, 42,
                new byte[] { 0x7c, 0x85, 0x8d, 14 })));
            Assert.False(receiver.Push(new(96, false, 65535, uint.MaxValue - 79, 42,
                new byte[] { 0x7c, 0x85, 0x8d, 14 })));
            Assert.True(receiver.Push(new(96, true, 0, uint.MaxValue - 79, 42,
                new byte[] { 0x7c, 0x45, 15, 16 })));
            using (MediaPacket first = Assert.IsType<MediaPacket>(receiver.Read()))
            {
                Assert.Equal(4, first.StreamIndex);
                Assert.Equal(0, first.PresentationTime!.Value.Value);
                Assert.True(first.IsKeyFrame);
                Assert.Equal(new byte[] { 0, 0, 0, 1, 0x67, 17, 0, 0, 0, 1, 0x68, 23, 0, 0, 0, 1, 0x65, 0x8d, 14, 15, 16 },
                    first.Data.ToArray());
            }

            Assert.True(receiver.Push(new(96, false, 1, 80, 42, new byte[] { 0x5c, 0x81, 9 })));
            Assert.True(receiver.Push(new(96, true, 3, 80, 42, new byte[] { 0x5c, 0x41, 10 })));
            Assert.Null(receiver.Read());
            Assert.True(receiver.Push(new(96, true, 4, 240, 42, new byte[] { 0x41, 11 })));
            Assert.Null(receiver.Read());
            Assert.True(receiver.Push(new(96, true, 5, 400, 42, new byte[] { 0x65, 0x8c })));
            using MediaPacket recovered = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.Equal(480, recovered.PresentationTime!.Value.Value);
            Assert.Equal(new byte[] { 0, 0, 0, 1, 0x65, 0x8c }, recovered.Data.ToArray());
        }

        [Theory]
        [InlineData("6540")]
        [InlineData("780002671100026540")]
        [InlineData("7C8540", "7C45FF")]
        [InlineData("7C85", "7C4540")]
        public void H264CannotRestartFromAnIdrContinuationAfterLoss(params string[] payloads)
        {
            MediaBufferAllocator allocator = new(16384);
            using RtpTrackReceiver receiver = new(96, new RtpH264DepacketizerFactory().Create(
                new(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 0, allocator)!);
            ushort sequence = 0;
            Push(0, true, [0x65, 0x80]);
            Assert.IsType<MediaPacket>(receiver.Read()).Dispose();
            sequence++;
            for (int i = 0; i < payloads.Length; i++)
            {
                Push(1, i == payloads.Length - 1, Convert.FromHexString(payloads[i]));
            }
            Assert.Null(receiver.Read());
            Push(2, true, [0x41, 0x80]);
            Assert.Null(receiver.Read());

            Push(3, false, [0x7c, 0x85]);
            Push(3, false, [0x7c, 0x45, 0x80]);
            Push(3, true, [0x65, 0x40]);
            using (MediaPacket picture = Assert.IsType<MediaPacket>(receiver.Read()))
            {
                Assert.True(picture.IsKeyFrame);
                Assert.Equal(new byte[] { 0, 0, 0, 1, 0x65, 0x80, 0, 0, 0, 1, 0x65, 0x40 }, picture.Data.ToArray());
            }
            sequence++;
            Push(4, true, [0x78, 0, 2, 0x65, 0x80, 0, 2, 0x65, 0x40]);
            using (MediaPacket aggregate = Assert.IsType<MediaPacket>(receiver.Read()))
            {
                Assert.True(aggregate.IsKeyFrame);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            void Push(uint time, bool marker, byte[] data) =>
                Assert.True(receiver.Push(new(96, marker, sequence++, time, 42, data)));
        }
    }
}
