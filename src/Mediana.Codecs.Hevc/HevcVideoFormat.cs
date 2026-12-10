// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcVideoFormat
    {
        public static VideoFormat Create(SequenceParameters sequence, VideoColorDescription? color,
            VideoAspectRatioDescription? aspect)
        {
            VideoPixelFormat pixels = GetPixelFormat(sequence) ??
                throw new NotSupportedException("The HEVC sample layout is not supported.");
            VideoInformation video = sequence.Video;
            if (video.ChromaLocation != video.BottomChromaLocation)
            {
                throw new NotSupportedException("Different top and bottom chroma locations are not represented in progressive HEVC output.");
            }
            VideoColorInfo labels = ReadColor(video);
            SampleAspectRatio? resolvedAspect = aspect is null ? video.AspectRatio : aspect.Resolve(video.AspectRatio);
            return new(sequence.VisibleWidth, sequence.VisibleHeight, pixels, labels, resolvedAspect, color);
        }

        internal static VideoPixelFormat? GetPixelFormat(SequenceParameters sequence) =>
            (sequence.ChromaFormat, sequence.BitDepth, sequence.Video.MatrixCoefficients) switch
            {
                (1, 8, _) => VideoPixelFormat.Yuv420P8,
                (1, 10, _) => VideoPixelFormat.Yuv420P10,
                (1, 12, _) => VideoPixelFormat.Yuv420P12,
                (2, 8, _) => VideoPixelFormat.Yuv422P8,
                (2, 10, _) => VideoPixelFormat.Yuv422P10,
                (2, 12, _) => VideoPixelFormat.Yuv422P12,
                (3, 8, 0) => VideoPixelFormat.GbrP8,
                (3, 10, 0) => VideoPixelFormat.GbrP10,
                (3, 12, 0) => VideoPixelFormat.GbrP12,
                (3, 8, _) => VideoPixelFormat.Yuv444P8,
                (3, 10, _) => VideoPixelFormat.Yuv444P10,
                (3, 12, _) => VideoPixelFormat.Yuv444P12,
                _ => null
            };

        internal static VideoColorInfo ReadColor(VideoInformation video)
        {
            ChromaLocation location = video.ChromaLocation switch
            {
                0 => ChromaLocation.Left,
                1 => ChromaLocation.Center,
                2 => ChromaLocation.TopLeft,
                3 => ChromaLocation.Top,
                4 => ChromaLocation.BottomLeft,
                5 => ChromaLocation.Bottom,
                _ => throw new InvalidDataException("Invalid HEVC chroma location.")
            };
            return new(CicpColorimetry.GetPrimaries(video.ColourPrimaries),
                CicpColorimetry.GetTransfer(video.TransferCharacteristics), CicpColorimetry.GetMatrix(video.MatrixCoefficients),
                video.FullRange ? ColorRange.Full : ColorRange.Limited, location);
        }
    }
}
