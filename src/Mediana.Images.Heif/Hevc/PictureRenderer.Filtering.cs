// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Hevc;
using Mediana.Core.Video;
using Mediana.Images.Heif.Container;
using Mediana.Processing;

namespace Mediana.Images.Heif.Hevc
{
    internal static partial class PictureRenderer
    {
        private static void RenderFilteredColor(DecodedPicture picture, ImageCrop crop, ColorConversion conversion,
            ChromaUpsamplingFilter filter, Span<byte> output, CancellationToken cancellationToken)
        {
            SequenceParameters sequence = picture.Sequence;
            ChromaLocation location = sequence.Video.ChromaLocation switch
            {
                0 => ChromaLocation.Left,
                1 => ChromaLocation.Center,
                2 => ChromaLocation.TopLeft,
                3 => ChromaLocation.Top,
                4 => ChromaLocation.BottomLeft,
                5 => ChromaLocation.Bottom,
                _ => throw new InvalidDataException("Invalid HEVC chroma sample location.")
            };
            ChromaUpsampler upsampler = new(sequence.VisibleWidth / sequence.SubWidthC, sequence.VisibleHeight / sequence.SubHeightC,
                sequence.SubWidthC, sequence.SubHeightC, location, filter);
            switch (sequence.LumaBitDepth)
            {
                case 8:
                    RenderFiltered(picture.Luma.ByteView, picture.Cb!.ByteView, picture.Cr!.ByteView,
                        sequence, crop, upsampler, conversion.ConvertRows, output, cancellationToken);
                    break;
                case 10:
                    RenderFiltered(picture.Luma.WordView, picture.Cb!.WordView, picture.Cr!.WordView,
                        sequence, crop, upsampler, conversion.ConvertRows, output, cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported component sample depth.");
            }
        }

        private static void RenderFiltered<T>(SamplePlaneView<T> luma, SamplePlaneView<T> cb, SamplePlaneView<T> cr,
            SequenceParameters sequence, ImageCrop crop, ChromaUpsampler upsampler, ColorRowConverter<T> convert,
            Span<byte> output, CancellationToken cancellationToken)
            where T : unmanaged, IBinaryInteger<T>, IUnsignedNumber<T>
        {
            int lumaOffset = sequence.CropTop * luma.Width + sequence.CropLeft;
            int chromaLeft = sequence.CropLeft / sequence.SubWidthC;
            int chromaTop = sequence.CropTop / sequence.SubHeightC;
            FilteredColorRenderer.Render(luma.Samples[lumaOffset..], luma.Width,
                cb.Samples[(chromaTop * cb.Width + chromaLeft)..], cb.Width,
                cr.Samples[(chromaTop * cr.Width + chromaLeft)..], cr.Width, crop, upsampler,
                (1 << sequence.ChromaBitDepth) - 1, convert, output, cancellationToken);
        }
    }
}
