// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Formats.Video
{
    internal static class H264VideoFormat
    {
        internal static VideoFormat? FromProgressiveSequence(H264SequenceParameterSet sequence, EncodedStreamInfo stream)
        {
            if (!sequence.FrameMbsOnly || H264SliceHeaderReader.GetUnsupportedReason(sequence) is not null ||
                (sequence.ChromaFormat == 1 && (sequence.Vui?.ChromaLocationTop ?? 0) != (sequence.Vui?.ChromaLocationBottom ?? 0)))
            {
                return null;
            }
            return Create(sequence, stream.ColorDescription, stream.AspectRatioDescription);
        }

        public static VideoFormat Create(H264SequenceParameterSet sequence, VideoColorDescription? colorDescription = null,
            VideoAspectRatioDescription? aspectRatioDescription = null, VideoScanMode scanMode = VideoScanMode.Progressive,
            int alphaBitDepth = 0)
        {
            H264VuiParameters vui = sequence.Vui ?? new H264VuiParameters();
            (int topLocation, int bottomLocation) = sequence.ChromaFormat switch
            {
                1 => (vui.ChromaLocationTop ?? 0, vui.ChromaLocationBottom ?? 0),
                2 or 3 => (2, 2),
                0 => (0, 0),
                _ => throw new NotSupportedException("The H.264 decoded chroma layout is unsupported.")
            };
            if (scanMode == VideoScanMode.Progressive && topLocation != bottomLocation)
            {
                throw new NotSupportedException("Different top and bottom field chroma locations are not represented in a progressive video format.");
            }
            SampleAspectRatio? codecAspect = ReadSampleAspectRatio(vui);
            SampleAspectRatio? aspect = aspectRatioDescription?.Resolve(codecAspect) ?? codecAspect;
            VideoPixelFormat pixels = ReadPixelFormat(sequence, alphaBitDepth)
                ?? throw new NotSupportedException("The H.264 decoded chroma layout is unsupported.");
            int height = scanMode switch
            {
                VideoScanMode.Progressive or VideoScanMode.TopFieldFirst or VideoScanMode.BottomFieldFirst => sequence.Height,
                VideoScanMode.TopField or VideoScanMode.BottomField => sequence.Height / 2,
                _ => throw new ArgumentOutOfRangeException(nameof(scanMode))
            };
            bool hasChromaLocation = pixels is PlanarVideoPixelFormat { ColorModel: PlanarColorModel.Yuv };
            VideoColorInfo color = ReadColor(vui, hasChromaLocation && topLocation == bottomLocation ? topLocation : null);
            if (scanMode != VideoScanMode.Progressive && hasChromaLocation)
            {
                color = color with { FieldChromaLocations = new(H264VuiParameters.GetChromaLocation(topLocation), H264VuiParameters.GetChromaLocation(bottomLocation)) };
            }
            return new VideoFormat(sequence.Width, height, pixels, color, aspect, colorDescription, scanMode, sequence.Height);
        }

        internal static VideoPixelFormat? ReadPixelFormat(H264SequenceParameterSet sequence, int alphaBitDepth = 0)
        {
            VideoPixelFormat? pixels = sequence.LumaBitDepth is >= 8 and <= 14
                ? H26xPixelFormats.Uniform(sequence.ChromaFormat, sequence.LumaBitDepth, sequence.Vui?.MatrixCoefficients)
                : null;
            if (alphaBitDepth == 0)
            {
                return pixels;
            }
            if (pixels is not PlanarVideoPixelFormat planar)
            {
                return null;
            }
            return (pixels, alphaBitDepth) switch
            {
                (VideoPixelFormat yuv, 8) when yuv == VideoPixelFormat.Yuv420P8 => VideoPixelFormat.Yuva420P8,
                _ => new PlanarVideoPixelFormat(FormattableString.Invariant($"{planar.Name}-a{alphaBitDepth}"), planar.ColorModel,
                    planar.BitDepth, planar.HorizontalSubsampling, planar.VerticalSubsampling, alphaBitDepth, planar.ChromaBitDepth)
            };
        }

        internal static SampleAspectRatio? ReadSampleAspectRatio(H264VuiParameters? vui) =>
            vui is { AspectRatioWidth: > 0, AspectRatioHeight: > 0 }
                ? new SampleAspectRatio(vui.AspectRatioWidth, vui.AspectRatioHeight) : null;

        internal static VideoColorInfo ReadColor(H264VuiParameters? parameters, int? location)
        {
            H264VuiParameters vui = parameters ?? new H264VuiParameters();
            ChromaLocation chromaLocation = location switch
            {
                null => ChromaLocation.Unspecified,
                int code => H264VuiParameters.GetChromaLocation(code)
            };
            ColorRange range = vui.FullRange switch
            {
                true => ColorRange.Full,
                false => ColorRange.Limited
            };
            return new VideoColorInfo(CicpColorimetry.GetPrimaries(vui.ColorPrimaries), CicpColorimetry.GetTransfer(vui.TransferCharacteristics),
                CicpColorimetry.GetMatrix(vui.MatrixCoefficients), range, chromaLocation);
        }
    }
}
