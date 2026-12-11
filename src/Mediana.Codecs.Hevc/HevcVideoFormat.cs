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
            VideoPixelFormat pixels = sequence.PixelFormat ??
                throw new NotSupportedException("The HEVC sample layout is not supported.");
            VideoInformation video = sequence.Video;
            if (HasDifferentFieldChromaLocations(sequence))
            {
                throw new NotSupportedException("Different top and bottom chroma locations are not represented in progressive HEVC output.");
            }
            VideoColorInfo labels = ReadColor(sequence);
            SampleAspectRatio? resolvedAspect = aspect is null ? video.AspectRatio : aspect.Resolve(video.AspectRatio);
            return new(sequence.VisibleWidth, sequence.VisibleHeight, pixels, labels, resolvedAspect, color);
        }

        internal static bool HasDifferentFieldChromaLocations(SequenceParameters sequence) =>
            sequence.ChromaFormat != 0 && sequence.Video.ChromaLocation != sequence.Video.BottomChromaLocation;

        internal static VideoPixelFormat? ResolvePixelFormat(SequenceParameters sequence)
        {
            if (sequence.ChromaFormat == 0) { return VideoPixelFormat.GetGray(sequence.LumaBitDepth); }

            bool uniform = sequence.LumaBitDepth == sequence.ChromaBitDepth;
            int matrix = sequence.Video.MatrixCoefficients;
            if (uniform)
            {
                VideoPixelFormat? standard = ResolveStandardColorFormat(sequence.ChromaFormat, sequence.LumaBitDepth, matrix);
                if (standard is not null) { return standard; }
            }
            if (matrix == 0)
            {
                if (!uniform) { return null; }
                if (sequence.ChromaFormat == 3)
                {
                    return new PlanarVideoPixelFormat(FormattableString.Invariant($"gbrp{sequence.LumaBitDepth}"),
                        PlanarColorModel.Gbr, sequence.LumaBitDepth);
                }
            }

            string subsampling = sequence.ChromaFormat switch
            {
                1 => "420",
                2 => "422",
                3 => "444",
                _ => throw new InvalidDataException("Invalid HEVC chroma format.")
            };
            string precision = uniform ? FormattableString.Invariant($"{sequence.LumaBitDepth}")
                : FormattableString.Invariant($"{sequence.LumaBitDepth}c{sequence.ChromaBitDepth}");
            return new PlanarVideoPixelFormat($"yuv{subsampling}p{precision}", PlanarColorModel.Yuv, sequence.LumaBitDepth,
                sequence.SubWidthC, sequence.SubHeightC, 0, sequence.ChromaBitDepth);
        }

        private static VideoPixelFormat? ResolveStandardColorFormat(int chromaFormat, int bitDepth, int matrix) =>
            (chromaFormat, bitDepth, matrix) switch
            {
                (1, 8, _) => VideoPixelFormat.Yuv420P8,
                (1, 9, _) => VideoPixelFormat.Yuv420P9,
                (1, 10, _) => VideoPixelFormat.Yuv420P10,
                (1, 12, _) => VideoPixelFormat.Yuv420P12,
                (1, 14, _) => VideoPixelFormat.Yuv420P14,
                (1, 16, _) => VideoPixelFormat.Yuv420P16,
                (2, 8, _) => VideoPixelFormat.Yuv422P8,
                (2, 9, _) => VideoPixelFormat.Yuv422P9,
                (2, 10, _) => VideoPixelFormat.Yuv422P10,
                (2, 12, _) => VideoPixelFormat.Yuv422P12,
                (2, 14, _) => VideoPixelFormat.Yuv422P14,
                (2, 16, _) => VideoPixelFormat.Yuv422P16,
                (3, 8, 0) => VideoPixelFormat.GbrP8,
                (3, 9, 0) => VideoPixelFormat.GbrP9,
                (3, 10, 0) => VideoPixelFormat.GbrP10,
                (3, 12, 0) => VideoPixelFormat.GbrP12,
                (3, 14, 0) => VideoPixelFormat.GbrP14,
                (3, 16, 0) => VideoPixelFormat.GbrP16,
                (3, 8, _) => VideoPixelFormat.Yuv444P8,
                (3, 9, _) => VideoPixelFormat.Yuv444P9,
                (3, 10, _) => VideoPixelFormat.Yuv444P10,
                (3, 12, _) => VideoPixelFormat.Yuv444P12,
                (3, 14, _) => VideoPixelFormat.Yuv444P14,
                (3, 16, _) => VideoPixelFormat.Yuv444P16,
                _ => null
            };

        internal static VideoColorInfo ReadColor(SequenceParameters sequence)
        {
            VideoInformation video = sequence.Video;
            ChromaLocation location = (sequence.ChromaFormat, video.ChromaLocation) switch
            {
                (0, _) => ChromaLocation.Unspecified,
                (_, 0) => ChromaLocation.Left,
                (_, 1) => ChromaLocation.Center,
                (_, 2) => ChromaLocation.TopLeft,
                (_, 3) => ChromaLocation.Top,
                (_, 4) => ChromaLocation.BottomLeft,
                (_, 5) => ChromaLocation.Bottom,
                _ => throw new InvalidDataException("Invalid HEVC chroma location.")
            };
            return new(CicpColorimetry.GetPrimaries(video.ColourPrimaries),
                CicpColorimetry.GetTransfer(video.TransferCharacteristics), CicpColorimetry.GetMatrix(video.MatrixCoefficients),
                video.FullRange ? ColorRange.Full : ColorRange.Limited, location);
        }
    }
}
