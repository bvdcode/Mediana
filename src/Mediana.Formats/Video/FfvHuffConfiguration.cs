// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using Mediana.Formats.Riff;

namespace Mediana.Formats.Video
{
    /// <summary>Planar version 3 FFVHUFF picture configuration.</summary>
    public readonly record struct FfvHuffConfiguration(int Width, int Height, int Precision, HuffYuvPredictor Predictor,
        int FieldStride, bool PictureTables, VideoPixelFormat PixelFormat, ReadOnlyMemory<byte> CodeLengths)
    {
        private const uint FourCc = 0x48564646;
        private const int ExtensionBytes = 4;
        public const string CodecId = "ffvhuff";

        public static bool IsBitmapCompression(uint value) => value == FourCc;

        public static bool UsesPlanarConfiguration(ReadOnlySpan<byte> data)
        {
            if (!BitmapInfoHeader.TryRead(data, out BitmapInfoHeader header) || !IsBitmapCompression(header.Compression) ||
                data.Length <= BitmapInfoHeader.Size + ExtensionBytes)
            {
                throw new InvalidDataException("The FFVHUFF bitmap configuration is incomplete.");
            }
            return data[BitmapInfoHeader.Size + 3] switch
            {
                0 => false,
                1 => true,
                _ => throw new NotSupportedException("The FFVHUFF configuration version is not supported."),
            };
        }

        public static FfvHuffConfiguration Read(ReadOnlyMemory<byte> configuration)
        {
            ReadOnlySpan<byte> data = configuration.Span;
            if (!UsesPlanarConfiguration(data) || !BitmapInfoHeader.TryRead(data, out BitmapInfoHeader header) ||
                header.Width <= 0 || header.Height <= 0 || header.Planes != 1)
            {
                throw new InvalidDataException("The planar FFVHUFF bitmap configuration is invalid.");
            }
            ReadOnlySpan<byte> extra = data[BitmapInfoHeader.Size..];
            HuffYuvPredictor predictor = extra[0] switch
            {
                0 => HuffYuvPredictor.Left,
                1 => HuffYuvPredictor.Gradient,
                2 => HuffYuvPredictor.Median,
                _ => throw new NotSupportedException("The planar FFVHUFF predictor is not supported."),
            };
            byte flags = extra[2];
            if ((flags & ~0x77) != 0)
            {
                throw new InvalidDataException("The FFVHUFF flags contain reserved bits.");
            }
            int precision = (extra[1] >> 4) + 1;
            int shiftX = extra[1] & 3;
            int shiftY = (extra[1] >> 2) & 3;
            bool alpha = (flags & 4) != 0;
            int fieldStride = (flags & 0x30) switch
            {
                0 => header.Height > 288 ? 2 : 1,
                0x10 => 2,
                0x20 => 1,
                _ => throw new InvalidDataException("The FFVHUFF field flag is reserved."),
            };
            if (precision is not (8 or 9 or 10 or 12 or 14 or 16) ||
                header.Width % (1 << shiftX) != 0 || header.Height % (1 << shiftY) != 0)
            {
                throw new NotSupportedException("The FFVHUFF sample geometry or precision is not supported.");
            }
            VideoPixelFormat format = GetPixelFormat(flags & 3, shiftX, shiftY, precision, alpha);
            return new(header.Width, header.Height, precision, predictor, fieldStride, (flags & 0x40) != 0,
                format, configuration[(BitmapInfoHeader.Size + ExtensionBytes)..]);
        }

        private static VideoPixelFormat GetPixelFormat(int model, int shiftX, int shiftY, int precision, bool alpha)
        {
            switch (model)
            {
                case 0 when shiftX == 0 && shiftY == 0 && !alpha && precision is 8 or 16:
                    return VideoPixelFormat.GetGray(precision);
                case 2 when shiftX == 0 && shiftY == 0 && (!alpha || precision == 8):
                    return new PlanarVideoPixelFormat(alpha ? $"gbrap{precision}" : $"gbrp{precision}",
                        PlanarColorModel.Gbr, precision, 1, 1, alpha ? precision : 0);
                case 1:
                    string subsampling = (shiftX, shiftY) switch
                    {
                        (0, 0) => "444",
                        (1, 0) => "422",
                        (1, 1) => "420",
                        (0, 1) when precision == 8 && !alpha => "440",
                        (2, 0) when precision == 8 && !alpha => "411",
                        (2, 2) when precision == 8 && !alpha => "410",
                        _ => throw new NotSupportedException("This FFVHUFF chroma sampling is not supported."),
                    };
                    if (alpha && precision is not (8 or 9 or 10 or 16))
                    {
                        throw new NotSupportedException("This FFVHUFF alpha precision is not supported.");
                    }
                    string prefix = alpha ? "yuva" : "yuv";
                    return new PlanarVideoPixelFormat($"{prefix}{subsampling}p{precision}", PlanarColorModel.Yuv,
                        precision, 1 << shiftX, 1 << shiftY, alpha ? precision : 0);
                default:
                    throw new NotSupportedException("The FFVHUFF color layout is not supported.");
            }
        }
    }
}
