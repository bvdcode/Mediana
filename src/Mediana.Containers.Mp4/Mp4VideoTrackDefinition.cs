// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Containers.Mp4
{
    /// <summary>An AVC, HEVC or AV1 video track for newly encoded ISO BMFF.</summary>
    public class Mp4VideoTrackDefinition : Mp4TrackDefinition
    {
        public Mp4VideoTrackDefinition(EncodedStreamInfo stream, VideoFormat format, uint trackId = 1, long timestampOffset = 0, MediaTimestamp? presentationEnd = null)
            : this(stream, format, trackId, quickTime: false, timestampOffset, presentationEnd)
        {
        }

        internal Mp4VideoTrackDefinition(EncodedStreamInfo stream, VideoFormat format, uint trackId, bool quickTime,
            long timestampOffset = 0, MediaTimestamp? presentationEnd = null)
            : base(stream, trackId, timestampOffset, presentationEnd)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(format.Width, ushort.MaxValue);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(format.Height, ushort.MaxValue);
            if (stream.Kind != MediaKind.Video || stream.DisplayMatrix is null)
            {
                throw new ArgumentException("A fragmented video track requires video and an explicit display matrix.", nameof(stream));
            }
            stream.DisplayMatrix.Value.Validate();
            switch (stream.CodecId)
            {
                case "h264":
                    StreamFormats.Avc.Require(stream.Format);
                    if (stream.Configuration.Length < 7 || stream.Configuration.Span[0] != 1)
                    {
                        throw new InvalidDataException("The AVC decoder configuration is invalid.");
                    }
                    SampleEntry = "avc3";
                    ConfigurationBox = "avcC";
                    break;
                case HevcDecoderConfiguration.CodecId:
                    StreamFormats.Hevc.Require(stream.Format);
                    HevcDecoderConfiguration.Read(stream.Configuration);
                    SampleEntry = "hev1";
                    ConfigurationBox = "hvcC";
                    break;
                case Av1CodecConfigurationRecord.CodecId:
                    StreamFormats.Av1.Require(stream.Format);
                    Av1CodecConfigurationRecord.Read(stream.Configuration.Span);
                    Av1ObuReader configuration = new(stream.Configuration.Span[Av1CodecConfigurationRecord.HeaderBytes..]);
                    if (!configuration.TryRead(out int type, out ReadOnlySpan<byte> sequence) || type != 1 || sequence.IsEmpty)
                    {
                        throw new NotSupportedException("MP4 AV1 writing requires an opening sequence header in av1C.");
                    }
                    SampleEntry = "av01";
                    ConfigurationBox = "av1C";
                    break;
                case ProResFrameHeader.CodecId when quickTime:
                    StreamFormats.ProRes.Require(stream.Format);
                    if (stream.CodecFourCc != ProResFrameHeader.StandardFourCc || !stream.Configuration.IsEmpty ||
                        format.PixelFormat != VideoPixelFormat.Yuv422P10 || format.ScanMode != VideoScanMode.Progressive)
                    {
                        throw new NotSupportedException("ProRes MOV writing requires a progressive ProRes 422 Standard track.");
                    }
                    SampleEntry = "apcn";
                    break;
                default:
                    throw new NotSupportedException("MP4 video writing requires AVC, HEVC or AV1 access units.");
            }
            Format = format;
            SampleAspectRatio = stream.AspectRatioDescription is VideoAspectRatioDescription aspect
                ? aspect.Resolve(format.SampleAspectRatio) : format.SampleAspectRatio;
        }

        public VideoFormat Format { get; }
        public SampleAspectRatio? SampleAspectRatio { get; }
        internal string SampleEntry { get; }
        internal string? ConfigurationBox { get; }

        internal static bool IsAv1(Mp4TrackDefinition track) => track is Mp4VideoTrackDefinition { SampleEntry: "av01" };

        internal static void ValidatePacket(Mp4TrackDefinition track, MediaPacket packet)
        {
            if (track is Mp4VideoTrackDefinition { SampleEntry: "apcn" } proRes)
            {
                ProResFrameHeader header = ProResFrameHeader.Read(packet.Data);
                if (header.FrameBytes != packet.Data.Length || header.Width != proRes.Format.Width || header.Height != proRes.Format.Height ||
                    header.ChromaFormat != 2 || header.AlphaType != 0 || header.ScanMode != VideoScanMode.Progressive || packet.IsKeyFrame == false)
                {
                    throw new InvalidDataException("The ProRes frame disagrees with its MOV track declaration.");
                }
                return;
            }
            if (!IsAv1(track)) { return; }
            Av1ObuReader obus = new(packet.Data.Span, allowImplicitFinalSize: true);
            bool hasFrame = false;
            bool hasSequence = false;
            bool reduced = false;
            while (obus.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                if (type == 8) { throw new InvalidDataException("MP4 AV1 samples cannot contain tile lists."); }
                if (type == 1 && !payload.IsEmpty)
                {
                    hasSequence = true;
                    reduced = (payload[0] & 8) != 0;
                }
                if (type is 3 or 6 && !hasFrame)
                {
                    if (packet.IsKeyFrame == true && (!hasSequence || payload.IsEmpty || (!reduced && (payload[0] & 0xf0) != 0x10)))
                    {
                        throw new InvalidDataException("An AV1 sync sample requires a sequence header and a shown key frame.");
                    }
                    hasFrame = true;
                }
            }
            if (!hasFrame) { throw new InvalidDataException("An MP4 AV1 sample requires a frame header."); }
        }

        internal override void WritePresentationSize(Mp4BoxWriter writer)
        {
            double width = Format.Width;
            if (SampleAspectRatio is SampleAspectRatio aspect) { width = width * aspect.Numerator / aspect.Denominator; }
            writer.UInt32(checked((uint)Math.Round(width * 65536, MidpointRounding.ToEven)));
            writer.UInt32(checked((uint)Format.Height << 16));
        }

        internal override void WriteMediaHeader(Mp4BoxWriter writer)
        {
            int vmhd = writer.Full("vmhd", 1);
            writer.Zeros(8);
            writer.End(vmhd);
        }

        internal override void WriteSampleEntry(Mp4BoxWriter writer)
        {
            int sample = writer.Begin(SampleEntry);
            writer.Zeros(6);
            writer.UInt16(1);
            writer.Zeros(16);
            writer.UInt16((ushort)Format.Width);
            writer.UInt16((ushort)Format.Height);
            writer.UInt32(72 << 16);
            writer.UInt32(72 << 16);
            writer.UInt32(0);
            writer.UInt16(1);
            writer.Zeros(32);
            writer.UInt16(24);
            writer.UInt16(ushort.MaxValue);
            if (ConfigurationBox is string configuration) { writer.Box(configuration, Stream.Configuration.Span); }
            if (SampleEntry == "apcn")
            {
                VideoColorInfo color = Format.GetColorInterpretation();
                int colr = writer.Begin("colr");
                writer.Bytes("nclc"u8);
                writer.UInt16((ushort)CicpColorimetry.GetPrimariesCode(color.Primaries));
                writer.UInt16((ushort)CicpColorimetry.GetTransferCode(color.Transfer));
                writer.UInt16((ushort)CicpColorimetry.GetMatrixCode(color.Matrix));
                writer.End(colr);
                writer.Box("fiel", [1, 0]);
            }
            if (SampleAspectRatio is SampleAspectRatio aspect)
            {
                int pasp = writer.Begin("pasp");
                writer.UInt32((uint)aspect.Numerator);
                writer.UInt32((uint)aspect.Denominator);
                writer.End(pasp);
            }
            writer.End(sample);
        }
    }
}
