// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using H26xPixelFormats = Mediana.Formats.Video.H26xPixelFormats;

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
            if (sequence.ChromaFormat == 0 || sequence.LumaBitDepth == sequence.ChromaBitDepth)
            {
                return H26xPixelFormats.Uniform(sequence.ChromaFormat, sequence.LumaBitDepth, sequence.Video.MatrixCoefficients);
            }
            if (sequence.Video.MatrixCoefficients == 0)
            {
                return null;
            }

            string subsampling = sequence.ChromaFormat switch
            {
                1 => "420",
                2 => "422",
                3 => "444",
                _ => throw new InvalidDataException("Invalid HEVC chroma format.")
            };
            string precision = FormattableString.Invariant($"{sequence.LumaBitDepth}c{sequence.ChromaBitDepth}");
            return new PlanarVideoPixelFormat($"yuv{subsampling}p{precision}", PlanarColorModel.Yuv, sequence.LumaBitDepth,
                sequence.SubWidthC, sequence.SubHeightC, 0, sequence.ChromaBitDepth);
        }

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
