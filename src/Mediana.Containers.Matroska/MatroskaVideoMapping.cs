// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Formats.Riff;
using Mediana.Formats.Video;

namespace Mediana.Containers.Matroska
{
    internal static class MatroskaVideoMapping
    {
        private const ulong UnknownDisplayUnit = 4;

        internal static bool TryGetFfv1AspectRatio(MatroskaVideoSettings video, out VideoAspectRatioDescription? aspectRatio)
        {
            aspectRatio = null;
            return video.PixelWidth <= int.MaxValue && video.PixelHeight <= int.MaxValue &&
                TryGetAspectRatio(video, out aspectRatio, requireYuv420: false);
        }

        internal static bool TryReadFfv1BitmapHeader(MatroskaTrack track, ReadOnlySpan<byte> codecPrivate,
            out BitmapInfoHeader bitmap, out VideoAspectRatioDescription? aspectRatio)
        {
            bitmap = default;
            aspectRatio = null;
            if (track.CodecId != MatroskaStreamFormats.VfwCodecId || track.Video is not MatroskaVideoSettings video ||
                track.ContentEncodings is not null || track.TrackOperation is not null ||
                !Ffv1StreamConfiguration.IsBitmapCompression(BitmapInfoHeader.ReadCompression(codecPrivate)) ||
                !TryGetFfv1AspectRatio(video, out aspectRatio))
            {
                return false;
            }
            if (!BitmapInfoHeader.TryRead(codecPrivate, out bitmap) || bitmap.Planes != 1 ||
                bitmap.Width <= 0 || bitmap.Height <= 0 || (ulong)bitmap.Width != video.PixelWidth || (ulong)bitmap.Height != video.PixelHeight)
            {
                throw new InvalidDataException("The Matroska FFV1 bitmap header is invalid or disagrees with the track dimensions.");
            }
            return true;
        }

        public static bool TryGetAspectRatio(MatroskaVideoSettings video, out VideoAspectRatioDescription? aspectRatio,
            bool requireYuv420 = true, int maximumBitDepth = 8, bool supportsAlpha = false)
        {
            aspectRatio = null;
            if (video.PixelWidth == 0 || video.PixelHeight == 0 || video.CropLeft != 0 || video.CropRight != 0 ||
                video.CropTop != 0 || video.CropBottom != 0 || video.Interlaced == 1 ||
                video.Projection is not null || video.DisplayUnit > UnknownDisplayUnit || video.StereoMode != 0 ||
                (video.AlphaMode != 0 && !(supportsAlpha && video.AlphaMode == 1)))
            {
                return false;
            }
            if (video.Colour is MatroskaColourSettings colour &&
                ((colour.BitsPerChannel != 0 && (colour.BitsPerChannel < 8 || colour.BitsPerChannel > (ulong)maximumBitDepth)) ||
                (requireYuv420 && ((colour.ChromaSubsamplingHorz is not (null or 1)) || (colour.ChromaSubsamplingVert is not (null or 1)))) ||
                (colour.CbSubsamplingHorz is not (null or 0)) || (colour.CbSubsamplingVert is not (null or 0))))
            {
                return false;
            }
            ulong? width = video.DisplayWidth;
            ulong? height = video.DisplayHeight;
            if (video.DisplayUnit == 0)
            {
                width ??= video.PixelWidth;
                height ??= video.PixelHeight;
            }
            if (video.DisplayUnit == UnknownDisplayUnit || width is not ulong displayWidth || height is not ulong displayHeight)
            {
                return true;
            }
            if (displayWidth == 0 || displayHeight == 0)
            {
                return false;
            }
            UInt128 numerator = (UInt128)displayWidth * video.PixelHeight;
            UInt128 denominator = (UInt128)displayHeight * video.PixelWidth;
            UInt128 a = numerator;
            UInt128 b = denominator;
            while (b != 0)
            {
                (a, b) = (b, a % b);
            }
            numerator /= a;
            denominator /= a;
            if (numerator > int.MaxValue || denominator > int.MaxValue)
            {
                return false;
            }
            aspectRatio = new(new((int)numerator, (int)denominator));
            return true;
        }
    }
}
