// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpLiveRateTests
    {
        [Theory]
        [InlineData(H264EntropyCoding.Cavlc, false)]
        [InlineData(H264EntropyCoding.Cabac, true)]
        public void TransportUpdatesKeepEveryPictureOnItsOriginalClock(H264EntropyCoding coding, bool serial)
        {
            MediaBufferAllocator allocator = new(1 << 22);
            TimeBase clock = new(1, 1000);
            VideoFormat format = H264EncoderTests.Format(64, 64);
            H264EncoderOptions options = new() { EntropyCoding = coding, RateControl = new() { BitRate = 256000 } };
            RtpPacketWriter writer = new(96, 21, 65531) { Transport = new(5, 65534) };
            byte[] datagram = new byte[400];
            byte[] control = new byte[1200];
            int updates = 0;
            using (RtpRateController sender = new(96000, 256000, 384000, 256, allocator, singleThreaded: serial))
            using (RtpTransportRecorder arrivals = new(1, 256, allocator))
            using (H264Encoder encoder = H264Encoder.Create(format, clock, allocator, options))
            using (RtpTrackReceiver receiver = new(96, new RtpH264DepacketizerFactory().Create(
                new(96, MediaKind.Video, "H264", 90000, 1, "packetization-mode=1"), 0, allocator)!))
            using (IMediaCodec<MediaPacket, VideoFrame> decoder = new H264AnnexBDecoderFactory().Create(receiver.Stream, allocator))
            {
                AvcAnnexBConverter converter = new(encoder.Stream.Configuration);
                receiver.SetOrigin(0, 65531);
                for (int i = 0; i < 48; ++i)
                {
                    using VideoFrame input = H264EncoderTests.Frame(format, allocator, i);
                    Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(input));
                    using MediaPacket encoded = encoder.Receive().Value!;
                    Assert.Equal(i == 0, encoded.IsKeyFrame);
                    using MediaBuffer access = converter.Convert(encoded.Data.Span, allocator, int.MaxValue, out _);
                    RtpH264Packetizer video = new(access.Memory);
                    TimeSpan sent = TimeSpan.FromMilliseconds(40 * i);
                    TimeSpan arrival = sent + TimeSpan.FromMilliseconds(10 + Math.Min(i, 12) * 2);
                    while (writer.TryWriteVideo(ref video, (uint)(3600 * i), datagram, out int size))
                    {
                        Assert.True(sender.RecordSent(writer.LastTransportSequence!.Value, size, sent));
                        Assert.True(RtpPacket.TryParse(datagram.AsMemory(0, size), out RtpPacket packet));
                        Assert.True(arrivals.Record(packet, 5, arrival));
                        Assert.True(receiver.Push(packet));
                    }
                    using MediaPacket received = Assert.IsType<MediaPacket>(receiver.Read());
                    Assert.Equal(input.Timestamp, received.PresentationTime);
                    Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(received));
                    using VideoFrame decoded = decoder.Receive().Value!;
                    Assert.Equal(input.Timestamp, decoded.Timestamp);
                    while (arrivals.TryWriteFeedback(writer.SynchronizationSource, control, out int bytes))
                    {
                        Assert.True(RtcpPacket.TryRead(control.AsSpan(0, bytes), out RtcpPacket message));
                        Assert.True(message.TryGetTransportFeedback(out RtcpTransportFeedback feedback));
                        if (sender.TryUpdate(feedback, arrival + TimeSpan.FromMilliseconds(5), out RtpRateEstimate update))
                        {
                            encoder.SetTargetBitRate(update.TargetBitRate);
                            ++updates;
                        }
                    }
                }
                Assert.True(updates >= 3);
                Assert.True(encoder.TargetBitRate < options.RateControl.BitRate);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
