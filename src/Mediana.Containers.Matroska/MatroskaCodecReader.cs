// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Riff;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal static class MatroskaCodecReader
    {
        public static async ValueTask<IReadOnlyList<MatroskaCodecConfiguration>> ReadAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, IReadOnlyList<MatroskaTrack> tracks, MatroskaPacketIndex index,
            MatroskaIndexOptions options, int maximumConfigurationBytes, int maximumTotalConfigurationBytes,
            CancellationToken token = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(tracks);
            ArgumentNullException.ThrowIfNull(index);
            options.Validate();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumTotalConfigurationBytes);
            if (tracks.Count != index.TrackCount)
            {
                throw new ArgumentException("The Matroska tracks and packet index must have the same declaration order.", nameof(tracks));
            }
            MatroskaCodecConfiguration[] configurations = new MatroskaCodecConfiguration[tracks.Count];
            int totalBytes = 0;
            for (int streamIndex = 0; streamIndex < tracks.Count; streamIndex++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaTrack track = tracks[streamIndex];
                if ((track.Type == 1 && track.Video is null) || (track.Type == 2 && track.Audio is null))
                {
                    throw new InvalidDataException("A Matroska video or audio track requires its corresponding settings.");
                }
                (MediaKind kind, string codecId, EncodedStreamFormat format, VideoAspectRatioDescription? aspectRatio) = Map(track);
                bool native = format == MatroskaStreamFormats.StoredFrames;
                bool mpegHeader = !native && codecId == Mp3FrameHeader.CodecId;
                int configurationBytes = format.ConfigurationSyntax == "none" ? 0 : mpegHeader ? Mp3FrameHeader.HeaderBytes :
                    GetConfigurationSize(track.CodecPrivate, source.Length, required: !native && codecId != Ffv1StreamConfiguration.CodecId);
                if (configurationBytes > maximumConfigurationBytes || configurationBytes > maximumTotalConfigurationBytes - totalBytes)
                {
                    throw new NotSupportedException("Matroska codec configurations exceed the configured byte limits.");
                }
                if (configurationBytes == 0)
                {
                    configurations[streamIndex] = new(CreateStream(streamIndex, kind, codecId, format, track, native, aspectRatio, []), null);
                    continue;
                }
                using WritableMediaBuffer bytes = allocator.Allocate(configurationBytes);
                Mp3FrameHeader? mp3 = null;
                if (mpegHeader)
                {
                    mp3 = await ReadMpegHeaderAsync(source, allocator, track, streamIndex, index, options, bytes.Memory, token).ConfigureAwait(false);
                }
                else
                {
                    await source.ReadExactlyAtAsync(track.CodecPrivate!.Value.DataOffset, bytes.Memory, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                MediaDuration? duration = null;
                ReadOnlySpan<byte> normalized = bytes.Memory.Span;
                uint? fourCc = null;
                if (native && MatroskaVideoMapping.TryReadFfv1BitmapHeader(track, normalized, out BitmapInfoHeader bitmap,
                    out VideoAspectRatioDescription? bitmapAspectRatio))
                {
                    codecId = Ffv1StreamConfiguration.CodecId;
                    format = StreamFormats.Ffv1;
                    native = false;
                    aspectRatio = bitmapAspectRatio;
                    fourCc = bitmap.Compression;
                    normalized = normalized[BitmapInfoHeader.Size..];
                }
                if (!native)
                {
                    switch (codecId)
                    {
                        case "h264":
                            if (bytes.Memory.Length < 7 || bytes.Memory.Span[0] != 1)
                            {
                                throw new InvalidDataException("Matroska AVC requires an AVCDecoderConfigurationRecord.");
                            }
                            break;
                        case AacConfiguration.CodecId:
                            AacConfiguration? aac = AacConfiguration.ReadAudioSpecificConfig(bytes.Memory.Span, out _);
                            if (aac is not null)
                            {
                                duration = new(aac.SamplesPerFrame, new TimeBase(1, aac.SampleRate));
                            }
                            break;
                        case HevcDecoderConfiguration.CodecId:
                            HevcDecoderConfiguration.Read(bytes.Memory);
                            break;
                        case Av1CodecConfigurationRecord.CodecId:
                            Av1CodecConfigurationRecord.Read(bytes.Memory.Span);
                            break;
                        case "mjpeg":
                        case "vp8":
                        case Ffv1StreamConfiguration.CodecId:
                        case OpusConfiguration.CodecId:
                        case VorbisIdentification.CodecId:
                            break;
                        case FlacConfiguration.CodecId:
                            normalized = MatroskaFlacConfiguration.ReadStreamInfo(normalized);
                            break;
                        case Mp3FrameHeader.CodecId:
                            duration = new(mp3!.SamplesPerFrame, new TimeBase(1, mp3.SampleRate));
                            break;
                        default:
                            throw new InvalidOperationException("The Matroska codec mapping is inconsistent.");
                    }
                }
                configurations[streamIndex] = new(CreateStream(streamIndex, kind, codecId, format, track, native, aspectRatio, normalized, fourCc), duration, mp3);
                totalBytes += configurationBytes;
            }
            token.ThrowIfCancellationRequested();
            return Array.AsReadOnly(configurations);
        }

        private static EncodedStreamInfo CreateStream(int streamIndex, MediaKind kind, string codecId,
            EncodedStreamFormat format, MatroskaTrack track, bool native, VideoAspectRatioDescription? aspectRatio,
            ReadOnlySpan<byte> configuration, uint? fourCc = null)
        {
            if (codecId == Ffv1StreamConfiguration.CodecId && !native)
            {
                configuration = Ffv1StreamConfiguration.Write((int)track.Video!.PixelWidth, (int)track.Video.PixelHeight, configuration);
            }
            return new(streamIndex, kind, codecId, format, MatroskaTrackClock.TimeBase,
                configuration, displayMatrix: kind == MediaKind.Video && !native ? VideoDisplayMatrix.Identity : null,
                colorDescription: !native && track.Video?.Colour is MatroskaColourSettings colour ? new MatroskaColorDescription(colour) : null,
                aspectRatioDescription: aspectRatio)
            {
                CodecFourCc = fourCc
            };
        }

        private static (MediaKind Kind, string CodecId, EncodedStreamFormat Format, VideoAspectRatioDescription? AspectRatio) Map(MatroskaTrack track)
        {
            MediaKind kind = track.Type switch
            {
                1 => MediaKind.Video,
                2 => MediaKind.Audio,
                17 => MediaKind.Subtitle,
                _ => MediaKind.Data
            };
            if (((track.CodecId is "V_MPEG4/ISO/AVC" or "V_MPEGH/ISO/HEVC" or "V_MJPEG" or "V_VP8" or "V_VP9" or "V_AV1" or "V_MPEG2" or
                MatroskaStreamFormats.Ffv1CodecId or MatroskaStreamFormats.VfwCodecId) && track.Type != 1) ||
                ((track.CodecId is "A_AAC" or "A_MPEG/L3" or "A_AC3" or "A_EAC3" or "A_DTS" or "A_OPUS" or "A_FLAC" or "A_VORBIS" or "A_PCM/INT/LIT" or "A_PCM/INT/BIG" or "A_PCM/FLOAT/IEEE") && track.Type != 2))
            {
                throw new InvalidDataException("The Matroska codec and track type disagree.");
            }
            if (track.ContentEncodings is not null || track.TrackOperation is not null)
            {
                return (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null);
            }
            return (track.Type, track.CodecId) switch
            {
                (1, "V_MPEG4/ISO/AVC") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect) =>
                    (kind, "h264", StreamFormats.Avc, aspect),
                (1, "V_MPEG4/ISO/AVC") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, "V_MPEGH/ISO/HEVC") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect, maximumBitDepth: 10) =>
                    (kind, HevcDecoderConfiguration.CodecId, StreamFormats.Hevc, aspect),
                (1, "V_MPEGH/ISO/HEVC") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, "V_AV1") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect, requireYuv420: false, maximumBitDepth: 12) =>
                    (kind, Av1CodecConfigurationRecord.CodecId, StreamFormats.Av1, aspect),
                (1, "V_AV1") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, "V_VP9") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect,
                    requireYuv420: false, maximumBitDepth: 12, supportsAlpha: true) =>
                    (kind, "vp9", track.Video!.AlphaMode == 1 ? StreamFormats.Vp9WithAlpha : StreamFormats.Vp9, aspect),
                (1, "V_VP9") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, "V_VP8") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect, supportsAlpha: true) =>
                    (kind, "vp8", track.Video!.AlphaMode == 1 ? StreamFormats.Vp8WithAlpha : StreamFormats.Vp8, aspect),
                (1, "V_VP8") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, "V_MPEG2") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect) =>
                    (kind, "mpeg2video", StreamFormats.Mpeg2Picture, aspect),
                (1, "V_MJPEG") when MatroskaVideoMapping.TryGetAspectRatio(track.Video!, out VideoAspectRatioDescription? aspect, requireYuv420: false) =>
                    (kind, "mjpeg", StreamFormats.Mjpeg, aspect),
                (1, "V_MJPEG") => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null),
                (1, MatroskaStreamFormats.Ffv1CodecId) when MatroskaVideoMapping.TryGetFfv1AspectRatio(track.Video!, out VideoAspectRatioDescription? aspect) =>
                    (kind, Ffv1StreamConfiguration.CodecId, StreamFormats.Ffv1, aspect),
                (2, "A_PCM/INT/LIT" or "A_PCM/INT/BIG" or "A_PCM/FLOAT/IEEE") when GetPcmStorage(track) is PcmSampleBlockFormat storage =>
                    (kind, PcmConfiguration.CodecId, storage, null),
                (2, "A_AAC") => (kind, AacConfiguration.CodecId, StreamFormats.Aac, null),
                (2, "A_MPEG/L3") => (kind, Mp3FrameHeader.CodecId, StreamFormats.Mp3, null),
                (2, "A_DTS") => (kind, DtsFrameHeader.CodecId, StreamFormats.Dts, null),
                (2, "A_OPUS") => (kind, OpusConfiguration.CodecId, StreamFormats.Opus, null),
                (2, "A_FLAC") => (kind, FlacConfiguration.CodecId, StreamFormats.FlacFrame, null),
                (2, "A_VORBIS") => (kind, VorbisIdentification.CodecId, StreamFormats.Vorbis, null),
                (2, "A_AC3") => (kind, Ac3FrameHeader.CodecId, StreamFormats.Ac3, null),
                (2, "A_EAC3") => (kind, Ac3FrameHeader.EnhancedCodecId, StreamFormats.Eac3Syncframe, null),
                (_, "V_MPEG4/ISO/AVC" or "V_MPEGH/ISO/HEVC" or "V_AV1" or "V_MJPEG" or "V_VP8" or "V_VP9" or "A_AAC" or "A_MPEG/L3" or "A_AC3" or "A_EAC3" or "A_DTS" or "A_OPUS") =>
                    throw new InvalidDataException("The Matroska codec and track type disagree."),
                _ => (kind, track.CodecId, MatroskaStreamFormats.StoredFrames, null)
            };
        }

        private static PcmSampleBlockFormat? GetPcmStorage(MatroskaTrack track)
        {
            MatroskaAudioSettings audio = track.Audio!.Value;
            bool floating = track.CodecId == "A_PCM/FLOAT/IEEE";
            if (audio.BitDepth is not ulong bits || (floating ? bits is not (32 or 64) : bits is not (8 or 16 or 24 or 32)) ||
                audio.SamplingFrequency is < 1 or > int.MaxValue || audio.SamplingFrequency != Math.Truncate(audio.SamplingFrequency) ||
                audio.OutputSamplingFrequency != audio.SamplingFrequency || audio.Channels > int.MaxValue / (bits / 8))
            {
                return null;
            }
            return new((int)audio.SamplingFrequency, (int)audio.Channels, (int)bits, floating, track.CodecId == "A_PCM/INT/BIG");
        }

        private static int GetConfigurationSize(EbmlElement? element, long? sourceLength, bool required)
        {
            if (element is null && !required)
            {
                return 0;
            }
            if (element is not EbmlElement value || value.DataOffset < 0 || value.EndOffset is not long end ||
                end < value.DataOffset || (required && end == value.DataOffset) ||
                (sourceLength is long length && end > length))
            {
                throw new InvalidDataException("The Matroska codec configuration is missing, empty or truncated.");
            }
            if (end - value.DataOffset > int.MaxValue)
            {
                throw new NotSupportedException("The Matroska codec configuration exceeds the supported byte range.");
            }
            return (int)(end - value.DataOffset);
        }

        private static async ValueTask<Mp3FrameHeader> ReadMpegHeaderAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MatroskaTrack track, int streamIndex, MatroskaPacketIndex index,
            MatroskaIndexOptions options, Memory<byte> destination, CancellationToken token)
        {
            if (index.GetPacketCount(streamIndex) == 0)
            {
                throw new NotSupportedException("Matroska MP3 configuration requires a first frame.");
            }
            MatroskaPacketAddress address = index.Locate(streamIndex, 0);
            using MatroskaBlockReader reader = new(source, allocator, options);
            MatroskaBlockHeader block = await reader.ReadAsync(index.GetBlock(address.BlockIndex).Element, token).ConfigureAwait(false);
            if (block.TrackNumber != track.Number)
            {
                throw new InvalidDataException("The Matroska MP3 block no longer matches its track.");
            }
            MatroskaFrameRange frame = reader.GetFrame(address.FrameIndex);
            if (frame.Length < Mp3FrameHeader.HeaderBytes)
            {
                throw new InvalidDataException("The first Matroska MP3 frame header is truncated.");
            }
            await source.ReadExactlyAtAsync(frame.Offset, destination, token).ConfigureAwait(false);
            Mp3FrameHeader header = Mp3FrameHeader.Read(destination.Span);
            if (header.FrameBytes != frame.Length)
            {
                throw new InvalidDataException("A Matroska MP3 frame must contain exactly one complete Layer III frame.");
            }
            return header;
        }
    }
}
