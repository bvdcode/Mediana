// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Riff;
using Mediana.Formats.Video;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private EncodedStreamInfo CreateStream(uint type, uint sampleSize, TimeBase clock, uint length, ReadOnlySpan<byte> format,
            VideoAspectRatioDescription? aspectRatio)
        {
            MediaDuration duration = new(length, clock);
            int streamIndex = tracks.Count;
            return type switch
            {
                0x73646976 => CreateVideoStream(streamIndex, sampleSize, clock, duration, format, aspectRatio),
                0x73647561 => CreateAudioStream(streamIndex, sampleSize, clock, duration, format),
                _ => new(streamIndex, MediaKind.Data, NativeId(type), NativeFormat, clock, format, codedDuration: duration)
            };
        }

        private static EncodedStreamInfo CreateVideoStream(int streamIndex, uint sampleSize, TimeBase clock,
            MediaDuration duration, ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio)
        {
            if (!BitmapInfoHeader.TryRead(format, out BitmapInfoHeader bitmap))
            {
                throw new InvalidDataException("An AVI video stream requires a complete bitmap header.");
            }
            uint compression = bitmap.Compression;
            if (IsAvcCompression(compression))
            {
                if (sampleSize != 0)
                {
                    throw new InvalidDataException("AVI AVC video requires one variable-size sample per chunk.");
                }
                return new(streamIndex, MediaKind.Video, "h264", StreamFormats.AvcAnnexBAccessUnit, clock,
                    ReadAvcExtra(format, bitmap.DeclaredSize), VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio);
            }
            if (compression == 0x47504a4d)
            {
                return new(streamIndex, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg, clock,
                    displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
            }
            if (TryCreateVpVideoStream(streamIndex, sampleSize, clock, duration, aspectRatio, compression) is EncodedStreamInfo vp)
            {
                return vp;
            }
            if (compression == 0x64737664)
            {
                return new(streamIndex, MediaKind.Video, DvFrameHeader.CodecId, StreamFormats.Dv, clock,
                    displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
            }
            if (Ffv1StreamConfiguration.IsBitmapCompression(compression))
            {
                return CreateFfv1VideoStream(streamIndex, clock, duration, format, aspectRatio, bitmap);
            }
            if (CreateIntraBitmapVideoStream(streamIndex, sampleSize, clock, duration, format, aspectRatio, compression) is EncodedStreamInfo intra)
            {
                return intra;
            }
            if (IsMpeg4VisualCompression(compression))
            {
                return CreateMpeg4VisualStream(streamIndex, clock, duration, format, aspectRatio, bitmap, compression);
            }
            if (IsMicrosoftMpeg4Compression(compression))
            {
                return CreateMicrosoftMpeg4Stream(streamIndex, clock, duration, format, aspectRatio, compression);
            }
            return new(streamIndex, MediaKind.Video, NativeId(compression), NativeFormat, clock, format, codedDuration: duration,
                aspectRatioDescription: aspectRatio);
        }

        private static EncodedStreamInfo? TryCreateVpVideoStream(int streamIndex, uint sampleSize, TimeBase clock,
            MediaDuration duration, VideoAspectRatioDescription? aspectRatio, uint compression)
        {
            const uint Vp80 = 0x30385056;
            const uint Vp90 = 0x30395056;
            if (compression is not (Vp80 or Vp90)) { return null; }
            if (sampleSize != 0)
            {
                throw new InvalidDataException("AVI VPx video requires one variable-size sample per chunk.");
            }
            (string codec, EncodedStreamFormat packetFormat) = compression switch
            {
                Vp80 => ("vp8", StreamFormats.Vp8),
                Vp90 => ("vp9", StreamFormats.Vp9),
                _ => throw new InvalidOperationException()
            };
            return new(streamIndex, MediaKind.Video, codec, packetFormat, clock,
                displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
        }

        private static EncodedStreamInfo CreateFfv1VideoStream(int streamIndex, TimeBase clock, MediaDuration duration,
            ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio, BitmapInfoHeader bitmap)
        {
            if (bitmap.Width <= 0 || bitmap.Height <= 0)
            {
                throw new InvalidDataException("An AVI FFV1 stream requires positive dimensions.");
            }
            return new(streamIndex, MediaKind.Video, Ffv1StreamConfiguration.CodecId, StreamFormats.Ffv1, clock,
                Ffv1StreamConfiguration.Write(bitmap.Width, bitmap.Height, format[BitmapInfoHeader.Size..]),
                VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio);
        }

        private static bool IsMpeg4VisualCompression(uint compression) => compression is
            0x34504d46 or 0x58564944 or 0x30355844 or 0x44495658 or 0x64697678 or 0x5634504d or 0x7634706d or 0x32564933;

        private static EncodedStreamInfo CreateMpeg4VisualStream(int streamIndex, TimeBase clock, MediaDuration duration,
            ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio, BitmapInfoHeader bitmap, uint compression)
        {
            ReadOnlySpan<byte> extension = format[bitmap.DeclaredSize..];
            ReadOnlySpan<byte> configuration = extension.ContainsAnyExcept((byte)0) ? extension : [];
            return new(streamIndex, MediaKind.Video, Mpeg4VisualConfiguration.CodecId, StreamFormats.Mpeg4Visual, clock,
                configuration, VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio)
            {
                CodecFourCc = compression
            };
        }

        private static bool IsMicrosoftMpeg4Compression(uint compression) => compression is 0x3334504d or 0x33564944 or 0x32564d57;

        private static EncodedStreamInfo CreateMicrosoftMpeg4Stream(int streamIndex, TimeBase clock, MediaDuration duration,
            ReadOnlySpan<byte> format, VideoAspectRatioDescription? aspectRatio, uint compression)
        {
            int width = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
            int height = BinaryPrimitives.ReadInt32LittleEndian(format[8..]);
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("An AVI Microsoft MPEG-4 stream requires positive dimensions.");
            }
            MicrosoftMpeg4Configuration config = new(width, height, format[BitmapInfoHeader.Size..].ToArray());
            (string codec, EncodedStreamFormat packetFormat) = compression switch
            {
                0x3334504d or 0x33564944 => (MicrosoftMpeg4Configuration.Version3CodecId, StreamFormats.MicrosoftMpeg4V3),
                0x32564d57 => (MicrosoftMpeg4Configuration.Wmv2CodecId, StreamFormats.Wmv2),
                _ => throw new InvalidOperationException()
            };
            return new(streamIndex, MediaKind.Video, codec, packetFormat, clock, config.Write(),
                VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio);
        }

        private static ReadOnlySpan<byte> ReadAvcExtra(ReadOnlySpan<byte> format, int bitmapSize)
        {
            int end = bitmapSize > BitmapInfoHeader.Size ? bitmapSize : format.Length;
            if (end != format.Length && (end % 2 == 0 || format.Length - end != 1 || format[end] != 0))
            {
                throw new InvalidDataException("The AVI AVC bitmap header has unexpected data after its declared size.");
            }
            return format[BitmapInfoHeader.Size..end];
        }

        private static bool IsAvcCompression(uint compression)
        {
            Span<byte> tag = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(tag, compression);
            for (int index = 0; index < tag.Length; index++)
            {
                if (tag[index] is >= (byte)'a' and <= (byte)'z') { tag[index] -= (byte)('a' - 'A'); }
            }
            return tag.SequenceEqual("H264"u8) || tag.SequenceEqual("X264"u8) ||
                tag.SequenceEqual("AVC1"u8) || tag.SequenceEqual("DAVC"u8);
        }

        private static string NativeId(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            foreach (byte item in bytes)
            {
                if (item < 32 || item > 126) { return $"avi.fourcc-{value:x8}"; }
            }
            return "avi." + Encoding.ASCII.GetString(bytes);
        }

        private static EncodedStreamFormat NativeFormat { get; } = new("avi.stream-format", "avi.chunk", EncodedPacketBoundary.ArbitraryBytes);
    }
}
