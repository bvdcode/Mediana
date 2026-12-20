// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal class MpegSystemsTrack(int index, MediaKind kind, string codec, string packetFraming, string? language = null)
    {
        public const int OpeningBytes = 16 * 1024;
        public static TimeBase Clock { get; } = new(1, 90_000);
        public EncodedStreamInfo Stream { get; private set; } = new(index, kind, codec, new("none", packetFraming, EncodedPacketBoundary.ArbitraryBytes), Clock);
        public StreamMetadata? Metadata { get; private set; }
        private FrameRate? nominalFrameRate;
        private long? reference;
        private long? firstPresentation;
        private long packetCount;
        private long payloadBytes;

        public MpegSystemsPacket? AddContiguous(long position, long end, MpegPesHeader header, int skipBytes)
        {
            long start = checked(position + header.HeaderLength + skipBytes);
            if (start > end) { throw new InvalidDataException("The MPEG PES private header exceeds its payload."); }
            if (start == end) { return null; }
            int length = checked((int)(end - start));
            return AddPayload(position, header, [new(start, length)], length, null);
        }

        public MpegSystemsPacket? Add(long position, IReadOnlyList<MpegPayloadRange> ranges,
            MpegPesHeader header, bool? randomAccess)
        {
            int skip = header.HeaderLength;
            int remaining = header.PayloadLength ?? int.MaxValue;
            List<MpegPayloadRange> payload = new(ranges.Count);
            int length = 0;
            foreach (MpegPayloadRange range in ranges)
            {
                int discard = Math.Min(range.Length, skip);
                skip -= discard;
                int count = Math.Min(range.Length - discard, remaining);
                if (count == 0) { continue; }
                payload.Add(new(range.Offset + discard, count));
                length = checked(length + count);
                remaining -= count;
            }
            if (skip != 0 || (header.PayloadLength is not null && remaining != 0))
            {
                throw new InvalidDataException("The MPEG PES payload is truncated.");
            }
            if (length == 0) { return null; }
            return AddPayload(position, header, payload.ToArray(), length, randomAccess);
        }

        private MpegSystemsPacket AddPayload(long position, MpegPesHeader header, MpegPayloadRange[] ranges,
            int length, bool? randomAccess)
        {
            packetCount++;
            payloadBytes = checked(payloadBytes + length);
            (MediaTimestamp? presentation, MediaTimestamp? decode) = ResolveTiming(header);
            return new(Stream.StreamIndex, position, ranges, length, presentation, decode, randomAccess);
        }

        public (MediaTimestamp? Presentation, MediaTimestamp? Decode) ResolveTiming(in MpegPesHeader header)
        {
            if (header.Pts is not long pts) { return default; }
            long dts = header.Dts ?? pts;
            long decode = Expand(dts, reference);
            long presentation = dts == pts ? decode : Expand(pts, decode);
            reference = decode;
            if (firstPresentation is null || presentation < firstPresentation.Value)
            {
                firstPresentation = presentation;
            }
            return (new(presentation, Clock), new(decode, Clock));
        }

        public void ReadPacketMetadata(ReadOnlySpan<byte> opening)
        {
            if (Stream.CodecId == "h264")
            {
                SetVideoRepresentation(Stream.CodecId, StreamFormats.AvcAnnexB, ReadAvcSequence(opening));
            }
            else if (Stream.Format.PacketFraming == StreamFormats.AacAdtsByteStream.PacketFraming)
            {
                byte[] asc = opening.Length >= AdtsFrameHeader.ByteLength && AdtsFrameHeader.HasSync(opening)
                    ? AdtsFrameHeader.Read(opening).ToAudioSpecificConfig() : [];
                Stream = new(Stream.StreamIndex, Stream.Kind, Stream.CodecId, StreamFormats.AacAdtsByteStream, Clock, asc);
            }
            else if (Stream.CodecId is "ac3" or "eac3" or "dts")
            {
                ReadSyncframeMetadata(opening);
            }
        }

        public void ReadFrameMetadata(ReadOnlySpan<byte> opening)
        {
            if (Stream.CodecId == "mpeg-audio")
            {
                ReadMpegAudioOpening(opening);
            }
            else if (Stream.CodecId is "mpeg1video" or "mpeg2video" or "mpeg-video" &&
                MpegVideoSequence.Read(opening) is MpegVideoSequence video)
            {
                string id = video.Mpeg2 ? "mpeg2video" : "mpeg1video";
                EncodedStreamFormat format = video.Mpeg2 ? StreamFormats.Mpeg2Video : StreamFormats.Mpeg1Video;
                SetVideoRepresentation(id, format, []);
                Metadata = video.Metadata;
                nominalFrameRate = video.Rate;
            }
        }

        private void ReadMpegAudioOpening(ReadOnlySpan<byte> opening)
        {
            if (!Mp2FrameHeader.TryRead(opening, out Mp2FrameHeader header))
            {
                Metadata = ReadMpegAudioMetadata(opening);
                return;
            }
            Stream = new(Stream.StreamIndex, MediaKind.Audio, Mp2FrameHeader.CodecId, StreamFormats.Mp2ByteStream,
                Clock, opening[..Mp2FrameHeader.HeaderBytes])
            {
                PresentationOrigin = firstPresentation is long time ? new(time, Clock) : null
            };
            Metadata = Mp2Track.CreateMetadata(header);
        }

        private void SetVideoRepresentation(string codecId, EncodedStreamFormat format, ReadOnlySpan<byte> configuration)
        {
            Stream = new(Stream.StreamIndex, MediaKind.Video, codecId, format, Clock, configuration, VideoDisplayMatrix.Identity)
            {
                PresentationOrigin = firstPresentation is long time ? new(time, Clock) : null
            };
        }

        private void ReadSyncframeMetadata(ReadOnlySpan<byte> opening)
        {
            EncodedStreamFormat format = Stream.CodecId switch
            {
                "ac3" => StreamFormats.Ac3ByteStream,
                "eac3" => StreamFormats.Eac3ByteStream,
                "dts" => StreamFormats.DtsByteStream,
                _ => throw new InvalidOperationException("Unexpected MPEG syncframe codec.")
            };
            Stream = new(Stream.StreamIndex, Stream.Kind, Stream.CodecId, format, Clock);
            if (format == StreamFormats.DtsByteStream)
            {
                if (opening.Length >= DtsFrameHeader.MaximumHeaderBytes)
                {
                    DtsFrameHeader dts = DtsFrameHeader.Read(opening);
                    string[] channels = dts.GetChannelOrder();
                    Metadata = new AudioStreamMetadata(dts.SampleRate, channels.Length, channelOrder: channels)
                    {
                        CodecProfile = new("DTS Core")
                    };
                }
                return;
            }
            if (opening.Length >= Ac3FrameHeader.HeaderBytes && opening[0] == 0x0b && opening[1] == 0x77)
            {
                Ac3FrameHeader ac3 = Ac3FrameHeader.Read(opening);
                Metadata = new AudioStreamMetadata(ac3.SampleRate, ac3.ChannelCount, channelOrder: ac3.GetChannelOrder())
                {
                    CodecProfile = new(ac3.IsEnhanced ? "E-AC-3" : "AC-3")
                };
            }
        }

        private static AudioStreamMetadata? ReadMpegAudioMetadata(ReadOnlySpan<byte> opening)
        {
            if (opening.Length < 4 || opening[0] != 0xff || (opening[1] & 0xe0) != 0xe0)
            {
                return null;
            }
            int version = opening[1] >> 3 & 3;
            int layer = opening[1] >> 1 & 3;
            int index = opening[2] >> 2 & 3;
            if (version == 1 || index == 3 || layer == 0) { return null; }
            ReadOnlySpan<int> rates = [44100, 48000, 32000];
            int rate = version switch
            {
                0 => rates[index] / 4,
                2 => rates[index] / 2,
                3 => rates[index],
                _ => throw new InvalidOperationException("Unexpected MPEG audio version.")
            };
            string profile = layer switch
            {
                1 => "Layer III",
                2 => "Layer II",
                3 => "Layer I",
                _ => throw new InvalidOperationException("Unexpected MPEG audio layer.")
            };
            bool mono = (opening[3] >> 6) == 3;
            return new(rate, mono ? 1 : 2, channelOrder: mono ? ["front-center"] : ["front-left", "front-right"])
            {
                CodecProfile = new(profile)
            };
        }

        public static ReadOnlySpan<byte> ReadAvcSequence(ReadOnlySpan<byte> data)
        {
            ReadOnlySpan<byte> startCode = [0, 0, 1];
            int index = data.IndexOf(startCode);
            while (index >= 0 && data.Length > index + startCode.Length)
            {
                ReadOnlySpan<byte> unit = data[(index + startCode.Length)..];
                int next = unit.IndexOf(startCode);
                if (next < 0) { break; }
                if ((unit[0] & 31) == 7)
                {
                    ReadOnlySpan<byte> sequence = unit[..next].TrimEnd((byte)0);
                    return sequence;
                }
                data = unit;
                index = next;
            }
            return [];
        }

        public ContainerStreamInfo DescribeOpening() => new(Stream.StreamIndex, null, language: language, averageFrameRate: nominalFrameRate);

        public ContainerStreamInfo Describe() => new(Stream.StreamIndex, null, null, new(packetCount, payloadBytes),
            language, null, null, nominalFrameRate);

        public ContainerStreamInfo ApplyIndex(MpegSystemsTrackIndex index, bool partial)
        {
            if (index.Framed)
            {
                EncodedStreamFormat format = Stream.CodecId switch
                {
                    "mpeg1video" => StreamFormats.Mpeg1Picture,
                    "mpeg2video" => StreamFormats.Mpeg2Picture,
                    Mp2FrameHeader.CodecId => StreamFormats.Mp2,
                    _ => throw new InvalidOperationException("The MPEG systems stream has no framed representation.")
                };
                Stream = new(Stream.StreamIndex, Stream.Kind, Stream.CodecId, format, Stream.TimeBase,
                    Stream.Configuration.Span, Stream.DisplayMatrix, index.Presentation?.Duration)
                {
                    PresentationOrigin = index.Presentation?.Start
                };
            }
            long indexedBytes = partial && index.Framed ? index.Packets.Sum(packet => (long)packet.Length) : payloadBytes;
            return new(Stream.StreamIndex, null, null, new(index.Packets.Count, indexedBytes, index.Presentation?.Duration),
                language, null, null, nominalFrameRate);
        }

        private static long Expand(long value, long? previous)
        {
            if (previous is not long anchor) { return value; }
            const long wrap = 1L << 33;
            long candidate = (anchor & ~(wrap - 1)) | value;
            long delta = candidate - anchor;
            if (delta >= wrap / 2) { return candidate - wrap; }
            if (delta < -wrap / 2) { return candidate + wrap; }
            return candidate;
        }
    }
}
