// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Video;

namespace Mediana.Containers.MpegTs
{
    internal class MpegTsTrack
    {
        private readonly AvcAnnexBConverter? avc;
        private readonly bool avcAnnexB;
        private readonly AacAdtsConverter? aac;
        private readonly AacConfiguration? adts;
        private readonly Mp3TransportFraming? mp3;
        private readonly Mp2FrameHeader? mp2;

        public MpegTsTrack(EncodedStreamInfo stream, int ordinal, MediaBufferAllocator allocator, int maximumConfigurationBytes)
        {
            Stream = stream;
            StreamIndex = stream.StreamIndex;
            Pid = MpegTsTables.FirstMediaPid + ordinal;
            switch (stream.Kind, stream.CodecId)
            {
                case (MediaKind.Video, "h264"):
                    avcAnnexB = stream.Format == StreamFormats.AvcAnnexBAccessUnit;
                    if (!avcAnnexB)
                    {
                        StreamFormats.Avc.Require(stream.Format);
                    }
                    Type = 0x1B;
                    PesStreamId = 0xE0 + ordinal;
                    avc = new(stream.Configuration, stream.ColorDescription, allocator, maximumConfigurationBytes, stream.AspectRatioDescription);
                    break;
                case (MediaKind.Audio, "aac"):
                    if (stream.Format == StreamFormats.AacAdts)
                    {
                        adts = AacConfiguration.ReadAudioSpecificConfig(stream.Configuration.Span, out string? reason)
                            ?? throw new NotSupportedException(reason);
                    }
                    else
                    {
                        StreamFormats.Aac.Require(stream.Format);
                        aac = new(stream.Configuration.Span);
                    }
                    Type = 0x0F;
                    PesStreamId = 0xC0 + ordinal;
                    break;
                case (MediaKind.Audio, Mp2FrameHeader.CodecId):
                    StreamFormats.Mp2.Require(stream.Format);
                    mp2 = Mp2FrameHeader.Read(stream.Configuration.Span);
                    Type = mp2.Value.Version switch
                    {
                        MpegAudioVersion.Mpeg1 => 0x03,
                        MpegAudioVersion.Mpeg2 => 0x04,
                        _ => throw new NotSupportedException("The MPEG audio version is not supported in MPEG-TS.")
                    };
                    PesStreamId = 0xC0 + ordinal;
                    break;
                case (MediaKind.Audio, "mp3"):
                    StreamFormats.Mp3.Require(stream.Format);
                    mp3 = new(stream.Configuration.Span);
                    Type = mp3.StreamType;
                    PesStreamId = 0xC0 + ordinal;
                    break;
                default:
                    throw new NotSupportedException("The TS writer supports AVC access units, raw or ADTS-framed AAC and MPEG-1/2 Layer II or III streams.");
            }
        }

        public int StreamIndex { get; }
        public EncodedStreamInfo Stream { get; }
        public int Pid { get; }
        public byte Type { get; }
        public int PesStreamId { get; }
        public int Counter { get; set; } = 15;
        public long? LastDecodeTime { get; set; }

        public long MaximumFramedBytes(long bytes, long accessUnits) =>
            avc?.GetMaximumOutputBytes(bytes, accessUnits, avcAnnexB)
                ?? (aac is null ? bytes : checked(bytes + 7L * accessUnits));

        public MediaBuffer Frame(MediaPacket packet, MediaBufferAllocator allocator, int maximumBytes, out bool idr)
        {
            ReadOnlySpan<byte> data = packet.Data.Span;
            if (avc is not null)
            {
                return avcAnnexB ? avc.Normalize(data, allocator, maximumBytes, out idr)
                    : avc.Convert(data, allocator, maximumBytes, out idr);
            }
            if (aac is not null)
            {
                idr = false;
                if (data.Length > maximumBytes - 7)
                {
                    throw new NotSupportedException("The ADTS frame exceeds the configured packet limit.");
                }
                return aac.Convert(data, allocator);
            }
            if (adts is not null)
            {
                idr = false;
                AdtsFrameLayout frame = new(data);
                frame.RequireConfiguration(adts);
                return packet.RetainData();
            }
            if (mp2 is Mp2FrameHeader expected)
            {
                idr = false;
                Mp2FrameHeader header = Mp2FrameHeader.Read(data);
                if (header.FrameBytes != data.Length || !header.MatchesStream(expected))
                {
                    throw new InvalidDataException("An MP2 packet must contain one complete frame matching the declared format.");
                }
                return packet.RetainData();
            }
            if (mp3 is not null)
            {
                idr = false;
                return mp3.Convert(data, allocator);
            }
            throw new InvalidOperationException("The TS track has no elementary stream framing.");
        }
    }
}
