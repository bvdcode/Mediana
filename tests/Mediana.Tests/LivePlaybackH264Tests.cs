// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class LivePlaybackH264Tests
    {
        [Fact]
        public void InBandParameterPacketsSurviveSkippedPicturesAndARecoveryReset()
        {
            MediaBufferAllocator allocator = new(1024 * 1024);
            EncodedStreamInfo stream = new(0, MediaKind.Video, "h264", StreamFormats.AvcAnnexBAccessUnit, new(1, 90000));
            EncodedStreamInfo configured = H264PcmStream.Create(0, 1);
            int size = BinaryPrimitives.ReadUInt16BigEndian(configured.Configuration.Span[6..]);
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new H264AnnexBDecoderFactory().Create(stream, allocator))
            {
                ILiveVideoRestart restart = Assert.IsAssignableFrom<ILiveVideoRestart>(decoder);
                using MediaPacket sequence = AnnexB(configured.Configuration.Span.Slice(8, size));
                using MediaPacket parameters = AnnexB(configured.Configuration.Span[(11 + size)..]);
                using MediaPacket dependent = AnnexB(H264PcmStream.Picture(1, 2, 21).AsSpan(4));
                using MediaPacket idr = AnnexB(H264PcmStream.Picture(0, 0, 78).AsSpan(4));
                Assert.False(restart.PrepareRestart(sequence, default));
                Assert.False(restart.PrepareRestart(parameters, default));
                Assert.False(restart.PrepareRestart(dependent, default));
                for (int i = 0; i < 2; i++)
                {
                    Assert.True(restart.PrepareRestart(idr, default));
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(idr));
                    using VideoFrame frame = decoder.Receive().Value;
                    Assert.Equal(78, frame.GetRow(0, 0)[0]);
                    restart.ResetPictures();
                }
                decoder.Reset();
                Assert.Throws<InvalidDataException>(() => decoder.TrySend(idr));
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            MediaPacket AnnexB(ReadOnlySpan<byte> nal) => H264DecoderTests.Packet(allocator, [0, 0, 0, 1, .. nal]);
        }
    }
}
