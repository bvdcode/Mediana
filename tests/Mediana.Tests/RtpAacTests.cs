// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpAacTests
    {
        private const string AacHbr = "mode=AAC-hbr;config=1210;sizeLength=13;indexLength=3;indexDeltaLength=3";
        private static readonly TimeBase aacClock = new(1, 44100);

        [Fact]
        public void GenericAacEmitsCompleteUnitsAndResumesAfterFragmentLoss()
        {
            MediaBufferAllocator allocator = new(8192);
            using IRtpDepacketizer decoder = Create("MPEG4-GENERIC", 44100, AacHbr, allocator);
            Push(decoder, Generic([2, 3], [0, 0], [11, 12, 21, 22, 23]), 0);
            Check(decoder, new(0, aacClock), [11, 12]);
            Check(decoder, new(1024, aacClock), [21, 22, 23]);

            Push(decoder, Generic([4], [0], [31, 32]), 2048, marker: false);
            Assert.Null(decoder.Read());
            Push(decoder, Generic([4], [0], [33, 34]), 2048);
            Check(decoder, new(2048, aacClock), [31, 32, 33, 34]);

            Push(decoder, Generic([5], [0], [41, 42]), 3072, marker: false);
            Push(decoder, Generic([5], [0], [44, 45]), 3072, missing: 1);
            Assert.Null(decoder.Read());
            Push(decoder, Generic([1], [0], [51]), 4096);
            Check(decoder, new(4096, aacClock), [51]);
            Assert.Null(decoder.Read());
        }

        [Fact]
        public void GenericAacDeinterleavesUnitsAndDrainsTheTail()
        {
            MediaBufferAllocator allocator = new(8192);
            using IRtpDepacketizer decoder = Create("MPEG4-GENERIC", 44100,
                AacHbr + ";constantDuration=1024;maxDisplacement=5120", allocator);
            for (int position = 0; position < 3; position++)
            {
                Push(decoder, Generic([1, 1, 1], [0, 2, 2], [(byte)position, (byte)(position + 3), (byte)(position + 6)]),
                    1024 * position);
            }
            decoder.CompleteInput();

            for (int position = 0; position < 9; position++)
            {
                Check(decoder, new(1024 * position, aacClock), [(byte)position]);
            }

            Assert.Null(decoder.Read());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void LowBitrateAacDrainsBothReorderingStagesAcrossAPacketGap()
        {
            MediaBufferAllocator allocator = new(8192);
            const string parameters = "mode=AAC-lbr;config=1210;sizeLength=6;indexLength=2;indexDeltaLength=2;" +
                "constantDuration=1024;maxDisplacement=5120";
            using RtpTrackReceiver receiver = new(96, Create("MPEG4-GENERIC", 44100, parameters, allocator));
            using RtpReorderBuffer reorder = new(receiver, TimeSpan.FromMinutes(1), allocator);
            Assert.True(reorder.Push(new(96, true, 1, 0, 33, new byte[] { 0, 16, 4, 5, 11, 13 })));
            Assert.False(reorder.Push(new(96, true, 4, 4096, 33, new byte[] { 0, 8, 4, 15 })));
            Assert.False(reorder.Push(new(96, true, 3, 3072, 33, new byte[] { 0, 8, 7, 14 })));
            Assert.Null(receiver.Read());
            foreach (int index in new[] { 0, 2, 3, 4 })
            {
                using MediaPacket packet = Assert.IsType<MediaPacket>(reorder.ReadRemaining());
                Assert.Equal(new MediaTimestamp(index * 1024, aacClock), packet.PresentationTime);
                Assert.Equal((byte)(11 + index), Assert.Single(packet.Data.ToArray()));
            }
            Assert.Null(reorder.ReadRemaining());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public void LatmReadsUnalignedPayloadAfterRepeatedAndReusedConfiguration()
        {
            MediaBufferAllocator allocator = new(8192);
            using IRtpDepacketizer decoder = Create("MP4A-LATM", 44100, "cpresent=1;config=400024203FC0", allocator);
            Push(decoder, Convert.FromHexString("200012101FE0105860"), 0);
            Check(decoder, new(0, aacClock), [11, 12]);
            Push(decoder, Convert.FromHexString("81058600"), 1024);
            Check(decoder, new(1024, aacClock), [11, 12]);
            Assert.Null(decoder.Read());
        }

        [Fact]
        public void LatmSplitsSubframesUsingAnExactClock()
        {
            MediaBufferAllocator allocator = new(8192);
            // One AAC-LC layer at 44.1 kHz, two subframes, frameLengthType 0.
            using IRtpDepacketizer decoder = Create("MP4A-LATM", 90000, "cpresent=0;config=410024203FC0", allocator);
            Assert.Equal(new byte[] { 0x12, 0x10 }, decoder.Stream.Configuration.ToArray());
            Push(decoder, [2, 11], 90000, marker: false);
            Assert.Null(decoder.Read());
            Push(decoder, [12, 3, 21, 22, 23], 90000);
            TimeBase common = new(1, 4410000);
            Check(decoder, new(4410000, common), [11, 12]);
            Check(decoder, new(4512400, common), [21, 22, 23]);
            Assert.Null(decoder.Read());
        }

        private static IRtpDepacketizer Create(string encoding, int clock, string parameters, MediaBufferAllocator allocator) =>
            Assert.IsAssignableFrom<IRtpDepacketizer>(new RtpAacDepacketizerFactory()
                .Create(new(96, MediaKind.Audio, encoding, clock, 2, parameters), 0, allocator));

        private static void Push(IRtpDepacketizer decoder, byte[] data, int timestamp, bool marker = true, int missing = 0) =>
            decoder.Push(new(96, marker, 0, (uint)timestamp, 33, data), new(timestamp, decoder.Stream.TimeBase), missing);

        private static void Check(IRtpDepacketizer decoder, MediaTimestamp time, byte[] expected)
        {
            using MediaPacket packet = Assert.IsType<MediaPacket>(decoder.Read());
            Assert.Equal(time, packet.PresentationTime);
            Assert.Equal(new MediaDuration(1024L * time.TimeBase.Denominator / aacClock.Denominator, time.TimeBase), packet.Duration);
            Assert.Equal(expected, packet.Data.ToArray());
        }

        private static byte[] Generic(int[] sizes, int[] indexes, byte[] units)
        {
            byte[] packet = new byte[2 + 2 * sizes.Length + units.Length];
            BinaryPrimitives.WriteUInt16BigEndian(packet, (ushort)(16 * sizes.Length));
            for (int i = 0; i < sizes.Length; i++)
            {
                BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2 + 2 * i), (ushort)((sizes[i] << 3) | indexes[i]));
            }
            units.CopyTo(packet.AsSpan(2 + 2 * sizes.Length));
            return packet;
        }
    }
}
