// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.Pcm;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtp;

namespace Mediana.Tests
{
    public class RtpL16Tests
    {
        [Fact]
        public void DecoderSharesOneNativeBufferWithPacketAndPreservesWireSamples()
        {
            byte[] input = [0x80, 0, 0, 0, 0xff, 0xff, 0x7f, 0xff];
            byte[] wire = input.ToArray();
            MediaBufferAllocator allocator = new(input.Length);
            using RtpTrackReceiver receiver = Create(new(96, MediaKind.Audio, "l16", 56000, 2), allocator);
            TimeBase clock = new(1, 56000);
            Assert.Equal(clock, receiver.Stream.TimeBase);
            Assert.Equal(PcmConfiguration.CodecId, receiver.Stream.CodecId);
            Assert.True(receiver.Push(new(96, false, 65535, uint.MaxValue - 1, 7, input)));
            input.AsSpan().Clear();
            using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(packet.IsKeyFrame);
            Assert.Equal(new MediaDuration(2, clock), packet.Duration);
            Assert.Equal(new MediaTimestamp(0, clock), packet.PresentationTime);
            using IMediaCodec<MediaPacket, AudioFrame> decoder = new PcmDecoderFactory().Create(receiver.Stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using AudioFrame frame = decoder.Receive().Value;
            Assert.Equal(packet.Data, frame.GetPlane(0));
            packet.Dispose();
            Assert.Equal(input.Length, allocator.AllocatedBytes);
            Assert.True(MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span)
                .SequenceEqual([short.MinValue, (short)0, (short)-1, short.MaxValue]));
            RtpL16Packetizer sender = new(frame);
            Assert.True(sender.TryWritePayload(input, out int written, out int ticks));
            Assert.Equal((wire.Length, 2), (written, ticks));
            Assert.Equal(wire, input);
            frame.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.True(receiver.Push(new(96, true, 1, 2, 7, input)));
            using MediaPacket next = Assert.IsType<MediaPacket>(receiver.Read());
            Assert.True(next.IsKeyFrame);
            Assert.Equal(new MediaTimestamp(4, clock), next.PresentationTime);
        }

        [Theory]
        [InlineData(1, null, "mono")]
        [InlineData(2, null, "front-left front-right")]
        [InlineData(3, null, "front-left front-right front-center")]
        [InlineData(4, null, "front-left front-center front-right back-center")]
        [InlineData(5, null, "front-left front-right front-center side-left side-right")]
        [InlineData(6, null, "front-left front-left-of-center front-center front-right front-right-of-center back-center")]
        [InlineData(4, "DV.LRLsRs", "front-left front-right side-left side-right")]
        [InlineData(4, "dv.lrcs", "front-left front-right front-center back-center")]
        [InlineData(4, "DV.LRCWo", "front-left front-right front-center low-frequency")]
        [InlineData(5, "DV.LRLsRsC", "front-left front-right side-left side-right front-center")]
        [InlineData(6, "DV.LRLsRsCS", "front-left front-right side-left side-right front-center back-center")]
        [InlineData(6, "DV.LmixRmixTWoQ1Q2", "mix-left mix-right T low-frequency Q1 Q2")]
        [InlineData(8, "DV.LRCWoLsRsLmixRmix", "front-left front-right front-center low-frequency side-left side-right mix-left mix-right")]
        [InlineData(8, "DV.LRCWoLs1Rs1Ls2Rs2", "front-left front-right front-center low-frequency surround-left-1 surround-right-1 surround-left-2 surround-right-2")]
        [InlineData(8, "DV.LRCWoLsRsLcRc", "front-left front-right front-center low-frequency side-left side-right front-left-of-center front-right-of-center")]
        public void ChannelGroupsMatchSignalingInMetadataAndDecodedAudio(int count, string? order, string layout)
        {
            string? parameters = order is null ? null : $"emphasis=50-15; channel-order={order}";
            byte[] wire = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                wire[2 * i + 1] = (byte)(i + 1);
            }
            MediaBufferAllocator allocator = new(wire.Length);
            using RtpTrackReceiver receiver = Create(new(99, MediaKind.Audio, "L16", 96000, count, parameters), allocator);
            RtpL16Format storage = Assert.IsType<RtpL16Format>(receiver.Stream.Format);
            Assert.Equal(order is not null, storage.HasCdPreEmphasis);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(new PcmStreamMetadataReader().Read(receiver.Stream));
            Assert.Equal(layout.Split(' '), metadata.ChannelOrder);
            Assert.Equal(16, metadata.BitsPerSample);
            Assert.True(receiver.Push(new(99, true, 10, 20, 50, wire)));
            using MediaPacket packet = Assert.IsType<MediaPacket>(receiver.Read());
            using IMediaCodec<MediaPacket, AudioFrame> decoder = new PcmDecoderFactory().Create(receiver.Stream, allocator);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
            using AudioFrame frame = decoder.Receive().Value;
            Assert.Equal(metadata.ChannelOrder, frame.Format.Channels);
            Assert.Equal(1, frame.SamplesPerChannel);
            Assert.Equal(Enumerable.Range(1, count).Select(i => (short)i),
                MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span).ToArray());
        }

        [Fact]
        public void RejectsPartialGroupsBeforeAllocatingAndIgnoresPaddingOnly()
        {
            MediaBufferAllocator allocator = new(1);
            using RtpTrackReceiver receiver = Create(new(99, MediaKind.Audio, "L16", 48000, 2), allocator);
            Assert.True(receiver.Push(new(99, false, 1, 0, 55, ReadOnlyMemory<byte>.Empty)));
            Assert.Null(receiver.Read());
            Assert.Throws<InvalidDataException>(() => receiver.Push(new(99, true, 2, 0, 55, new byte[6])));
            Assert.Null(receiver.Read());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(10, 48000, 2, null)]
        [InlineData(11, 44100, 2, null)]
        [InlineData(0, 8000, 1, null)]
        [InlineData(100, 0, 2, null)]
        [InlineData(100, 44100, 0, null)]
        [InlineData(100, 44100, int.MaxValue, null)]
        [InlineData(100, 44100, 2, "channel-order=DV.LRCS")]
        [InlineData(100, 44100, 4, "channel-order=unknown")]
        [InlineData(100, 44100, 2, "emphasis=unknown")]
        public void RefusesInconsistentDescriptions(byte id, int rate, int channels, string? parameters)
        {
            RtpPayloadDescription description = new(id, MediaKind.Audio, "L16", rate, channels, parameters);
            Assert.Null(new RtpAudioDepacketizerFactory().Create(description, 0, new MediaBufferAllocator(1024)));
        }

        private static RtpTrackReceiver Create(RtpPayloadDescription mapping, MediaBufferAllocator allocator) =>
            new(mapping.PayloadType, new RtpAudioDepacketizerFactory().Create(mapping, 4, allocator)!);
    }
}
