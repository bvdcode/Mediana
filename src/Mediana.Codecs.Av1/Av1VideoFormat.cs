// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal static class Av1VideoFormat
    {
        private static readonly VideoPixelFormat Gray8 = new("gray8", new VideoPlaneFormat(1, 1, 1));
        private static readonly VideoPixelFormat Gray10 = new("gray10", new VideoPlaneFormat(1, 1, 2));
        private static readonly VideoPixelFormat Gray12 = new("gray12", new VideoPlaneFormat(1, 1, 2));

        internal static VideoFormat Create(Av1FrameHeader header, EncodedStreamInfo stream)
        {
            Av1SequenceHeader geometry = header.PixelGeometry;
            VideoColorInfo color = ReadColor(geometry);
            SampleAspectRatio aspect = ReadAspectRatio(geometry, header.RenderWidth, header.RenderHeight);
            return new(geometry.Width, geometry.Height, ReadPixelFormat(geometry), color,
                stream.AspectRatioDescription?.Resolve(aspect) ?? aspect, stream.ColorDescription);
        }

        internal static SampleAspectRatio ReadAspectRatio(Av1SequenceHeader geometry, int renderWidth, int renderHeight)
        {
            long numerator = (long)renderWidth * geometry.Height;
            long denominator = (long)renderHeight * geometry.Width;
            long divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
            return new(checked((int)(numerator / divisor)), checked((int)(denominator / divisor)));
        }

        internal static VideoColorInfo ReadColor(Av1SequenceHeader geometry) =>
            new(CicpColorimetry.GetPrimaries(geometry.ColorPrimaries), CicpColorimetry.GetTransfer(geometry.TransferCharacteristics),
                CicpColorimetry.GetMatrix(geometry.MatrixCoefficients), geometry.FullRange ? ColorRange.Full : ColorRange.Limited,
                geometry.ChromaPosition switch
                {
                    0 => ChromaLocation.Unspecified,
                    1 => ChromaLocation.Left,
                    2 => ChromaLocation.TopLeft,
                    _ => throw new InvalidDataException("The AV1 chroma location is invalid.")
                });

        internal static VideoChromaSampling ReadChromaSampling(Av1SequenceHeader geometry) =>
            (geometry.Monochrome, geometry.FullChromaWidth, geometry.FullChromaHeight) switch
            {
                (true, false, false) => VideoChromaSampling.Monochrome,
                (false, false, false) => VideoChromaSampling.Sampling420,
                (false, false, true) => VideoChromaSampling.Sampling422,
                (false, true, true) => VideoChromaSampling.Sampling444,
                _ => throw new InvalidDataException("The AV1 chroma sampling is invalid.")
            };

        internal static VideoPixelFormat ReadPixelFormat(Av1SequenceHeader geometry) =>
            (ReadChromaSampling(geometry), geometry.BitDepth, geometry.MatrixCoefficients == 0) switch
            {
                (VideoChromaSampling.Monochrome, 8, false) => Gray8,
                (VideoChromaSampling.Monochrome, 10, false) => Gray10,
                (VideoChromaSampling.Monochrome, 12, false) => Gray12,
                (VideoChromaSampling.Sampling420, 8, false) => VideoPixelFormat.Yuv420P8,
                (VideoChromaSampling.Sampling420, 10, false) => VideoPixelFormat.Yuv420P10,
                (VideoChromaSampling.Sampling420, 12, false) => VideoPixelFormat.Yuv420P12,
                (VideoChromaSampling.Sampling422, 8, false) => VideoPixelFormat.Yuv422P8,
                (VideoChromaSampling.Sampling422, 10, false) => VideoPixelFormat.Yuv422P10,
                (VideoChromaSampling.Sampling422, 12, false) => VideoPixelFormat.Yuv422P12,
                (VideoChromaSampling.Sampling444, 8, false) => VideoPixelFormat.Yuv444P8,
                (VideoChromaSampling.Sampling444, 10, false) => VideoPixelFormat.Yuv444P10,
                (VideoChromaSampling.Sampling444, 12, false) => VideoPixelFormat.Yuv444P12,
                (VideoChromaSampling.Sampling444, 8, true) => VideoPixelFormat.GbrP8,
                (VideoChromaSampling.Sampling444, 10, true) => VideoPixelFormat.GbrP10,
                (VideoChromaSampling.Sampling444, 12, true) => VideoPixelFormat.GbrP12,
                _ => throw new InvalidDataException("The AV1 pixel format is invalid.")
            };

        internal static PlaneLayout[] Layout(Av1SequenceHeader geometry)
        {
            int sampleBytes = geometry.BitDepth switch
            {
                8 => 1,
                10 or 12 => 2,
                _ => throw new InvalidDataException("The AV1 sample depth is invalid.")
            };
            int stride = checked(geometry.Stride * sampleBytes);
            int rowBytes = checked(geometry.Width * sampleBytes);
            if (geometry.Monochrome)
            {
                return [new(0, stride, rowBytes, geometry.Height)];
            }
            int chromaWidth = checked(geometry.PlaneVisibleWidth(1) * sampleBytes);
            int chromaHeight = geometry.PlaneVisibleHeight(1);
            int chromaStride = checked(geometry.PlaneStride(1) * sampleBytes);
            return [new(0, stride, rowBytes, geometry.Height),
                new(checked(geometry.PlaneOffset(1) * sampleBytes), chromaStride, chromaWidth, chromaHeight),
                new(checked(geometry.PlaneOffset(2) * sampleBytes), chromaStride, chromaWidth, chromaHeight)];
        }
    }
}
