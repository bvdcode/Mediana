// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class H264SliceGroupTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnnexBFinishesPicturesWithSlicesArrivingOutOfAddressOrder(bool groups)
        {
            byte[] sequence = H264MetadataTestInput.Sequence(widthMbs: 2, heightMapUnits: 2);
            byte[] picture = H264MetadataTestInput.Picture(groups: groups);
            int[] first = groups ? [1, 3] : [2, 3];
            int[] second = groups ? [0, 2] : [0, 1];
            byte[] input = [.. Unit(sequence), .. Unit(picture),
                .. Unit(PcmSlice(0, first)), .. Unit(PcmSlice(0, second)),
                .. Unit(PcmSlice(1, first)), .. Unit(PcmSlice(1, second))];
            MediaBufferAllocator allocator = new(1024 * 1024);
            EncodedStreamInfo stream = new(0, MediaKind.Video, "h264", StreamFormats.AvcAnnexB, new TimeBase(1, 25));
            using IMediaCodec<MediaPacket, VideoFrame> decoder = new H264AnnexBDecoderFactory().Create(stream, allocator);
            int count = 0;
            for (int offset = 0; offset < input.Length; offset += 37)
            {
                using MediaPacket packet = H264DecoderTests.Packet(allocator, input.AsSpan(offset, Math.Min(37, input.Length - offset)).ToArray());
                Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
                Assert.Equal(CodecOutputStatus.InputRequired, Drain(decoder, ref count));
            }
            decoder.CompleteInput();
            Assert.Equal(CodecOutputStatus.EndOfStream, Drain(decoder, ref count));
            Assert.Equal(2, count);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static byte[] PcmSlice(int id, ReadOnlySpan<int> addresses)
        {
            StringBuilder bits = new(H264TestBits.Ue(addresses[0]));
            bits.Append(H264TestBits.Ue(2)).Append("10000").Append(H264TestBits.Ue(id)).Append("0000001").Append(H264TestBits.Ue(1));
            foreach (int address in addresses)
            {
                bits.Append(H264TestBits.Ue(25));
                bits.Append('0', (8 - bits.Length % 8) % 8);
                string luma = Convert.ToString(24 + id * 3 + address * 40, 2).PadLeft(8, '0');
                for (int index = 0; index < 256; index++)
                {
                    bits.Append(luma);
                }
                for (int index = 0; index < 128; index++)
                {
                    bits.Append("10000000");
                }
            }
            return [0x65, .. H264TestBits.Rbsp(bits.ToString())];
        }

        private static byte[] Unit(byte[] nal) => [0, 0, 1, .. nal];

        private static CodecOutputStatus Drain(IMediaCodec<MediaPacket, VideoFrame> decoder, ref int count)
        {
            CodecOutput<VideoFrame> result = decoder.Receive();
            while (result.Status == CodecOutputStatus.Available)
            {
                using VideoFrame frame = result.Value;
                for (int y = 0; y < 32; y++)
                {
                    ReadOnlySpan<byte> row = frame.GetRow(0, y);
                    Assert.False(row[..16].ContainsAnyExcept((byte)(24 + count * 3 + y / 16 * 80)));
                    Assert.False(row[16..].ContainsAnyExcept((byte)(64 + count * 3 + y / 16 * 80)));
                }
                count++;
                result = decoder.Receive();
            }
            return result.Status;
        }
    }
}
