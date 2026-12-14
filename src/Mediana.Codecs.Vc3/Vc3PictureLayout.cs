// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    internal class Vc3PictureLayout
    {
        internal Vc3PictureLayout(Vc3CodingUnitHeader header, EncodedStreamInfo stream, bool separateMatte)
        {
            PixelFormat = CreatePixelFormat(header, separateMatte);
            VideoScanMode scan = (header.IsInterlaced, header.FieldCountCode) switch
            {
                (false, _) => VideoScanMode.Progressive,
                (true, 1 or 2) => VideoScanMode.TopFieldFirst,
                (true, 3) => VideoScanMode.BottomFieldFirst,
                _ => throw new InvalidDataException("The VC-3 field order is invalid."),
            };
            Format = new(header.Width, header.FrameHeight, PixelFormat, header.Color,
                stream.AspectRatioDescription?.Value ?? header.AspectRatio, stream.ColorDescription, scan);
            Planes = Format.CreateTightLayout();
            int codedWidth = header.ColumnCount * 16;
            int codedHeight = header.RowCount * (header.Profile.SeparateFields ? 32 : 16);
            int offset = 0;
            for (int i = 0; i < Planes.Length; i++)
            {
                VideoPlaneFormat plane = PixelFormat.Planes[i];
                int stride = codedWidth / plane.HorizontalSubsampling * plane.BytesPerElement;
                Planes[i] = Planes[i] with { Offset = offset, Stride = stride };
                offset = checked(offset + stride * (codedHeight / plane.VerticalSubsampling));
            }
            Bytes = offset;
        }

        internal VideoFormat Format { get; }
        internal PlanarVideoPixelFormat PixelFormat { get; }
        internal PlaneLayout[] Planes { get; }
        internal int Bytes { get; }

        internal static PlanarVideoPixelFormat CreatePixelFormat(Vc3CodingUnitHeader header, bool separateMatte)
        {
            int alpha = header.HasAlpha || separateMatte ? header.Precision : 0;
            if (header.IsRgb)
            {
                string rgbName = alpha == 0 ? $"gbrp{header.Precision}" : $"gbrap{header.Precision}";
                return new(rgbName, PlanarColorModel.Gbr, header.Precision, 1, 1, alpha);
            }
            (string name, int horizontal, int vertical) = header.Sampling switch
            {
                VideoChromaSampling.Sampling420 => ("420", 2, 2),
                VideoChromaSampling.Sampling422 => ("422", 2, 1),
                VideoChromaSampling.Sampling444 => ("444", 1, 1),
                _ => throw new InvalidDataException("The VC-3 chroma format is invalid."),
            };
            string prefix = alpha == 0 ? "yuv" : "yuva";
            return new($"{prefix}{name}p{header.Precision}", PlanarColorModel.Yuv, header.Precision, horizontal, vertical, alpha);
        }
    }
}
