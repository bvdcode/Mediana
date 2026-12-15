// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Video;

namespace Mediana.Containers.Matroska
{
    internal abstract class MatroskaMuxTrack(int number, string codec, ReadOnlyMemory<byte> configuration)
    {
        public int Number { get; } = number;
        public string Codec { get; } = codec;
        public ReadOnlyMemory<byte> Configuration { get; } = configuration;
        public virtual long CodecDelay => 0;
        public long LastTimestamp { get; private set; } = -1;

        internal static MatroskaMuxTrack Create(EncodedStreamInfo stream, int number, bool webm)
        {
            switch (stream.Kind, stream.CodecId)
            {
                case (MediaKind.Video, Ffv1StreamConfiguration.CodecId) when !webm:
                    StreamFormats.Ffv1.Require(stream.Format);
                    Ffv1StreamConfiguration ffv1 = Ffv1StreamConfiguration.Read(stream.Configuration);
                    if (ffv1.ExtraData.IsEmpty || stream.VideoDimensions is not { } dimensions ||
                        ffv1.Width != dimensions.Width || ffv1.Height != dimensions.Height)
                    {
                        throw new InvalidDataException("The FFV1 stream requires a version 3 configuration record and matching coded dimensions.");
                    }
                    return new MatroskaMuxVideo(number, MatroskaStreamFormats.Ffv1CodecId, stream, ffv1.ExtraData);
                case (MediaKind.Video, "vp8"):
                    if (stream.Format != StreamFormats.Vp8WithAlpha) { StreamFormats.Vp8.Require(stream.Format); }
                    return new MatroskaMuxVideo(number, "V_VP8", stream, default);
                case (MediaKind.Video, "vp9"):
                    if (stream.Format != StreamFormats.Vp9WithAlpha) { StreamFormats.Vp9.Require(stream.Format); }
                    return new MatroskaMuxVideo(number, "V_VP9", stream, default);
                case (MediaKind.Video, Av1CodecConfigurationRecord.CodecId):
                    StreamFormats.Av1.Require(stream.Format);
                    Av1CodecConfigurationRecord.Read(stream.Configuration.Span);
                    return new MatroskaMuxVideo(number, "V_AV1", stream, stream.Configuration);
                case (MediaKind.Audio, OpusConfiguration.CodecId):
                    StreamFormats.Opus.Require(stream.Format);
                    return new MatroskaMuxAudio(number, stream.Configuration, OpusConfiguration.Read(stream.Configuration.Span));
                case (MediaKind.Audio, VorbisIdentification.CodecId):
                    StreamFormats.Vorbis.Require(stream.Format);
                    return new MatroskaMuxAudio(number, stream.Configuration, VorbisConfiguration.Read(stream.Configuration));
                default:
                    throw new NotSupportedException($"The selected container cannot write {stream.Kind} track {stream.StreamIndex} ({stream.CodecId}).");
            }
        }

        internal abstract void WriteSettings(EbmlOutput output, bool webm);
        internal abstract MatroskaMuxFrame Describe(MediaPacket packet, long start, TimeBase clock);

        internal MatroskaMuxFrame Prepare(MediaPacket packet, TimeBase clock)
        {
            if (packet.Data.IsEmpty || packet.PresentationTime is not MediaTimestamp pts)
            {
                throw new InvalidDataException("Matroska blocks require a payload and a presentation timestamp.");
            }
            long start = pts.Rescale(MatroskaTrackClock.TimeBase, TimestampRounding.NearestEven).Value;
            MatroskaMuxFrame frame = Describe(packet, start, clock);
            LastTimestamp = frame.Timestamp;
            return frame;
        }

        protected static long Ticks(long nanoseconds, TimeBase clock) =>
            new MediaTimestamp(nanoseconds, MatroskaTrackClock.TimeBase).Rescale(clock, TimestampRounding.NearestEven).Value;
    }
}
