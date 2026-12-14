// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Video;
using Mediana.Formats.Riff;

namespace Mediana.Formats.Video
{
    /// <summary>Classic HuffYUV configuration derived from its Windows bitmap header.</summary>
    public readonly struct HuffYuvConfiguration
    {
        private const uint UpperFourCc = 0x55594648;
        private const uint LowerFourCc = 0x75796668;

        private HuffYuvConfiguration(int width, int height, int codedBits, HuffYuvPredictor predictor,
            bool decorrelate, int fieldStride, ReadOnlyMemory<byte> codeLengths, bool pictureTables)
        {
            Width = width;
            Height = height;
            CodedBits = codedBits;
            Predictor = predictor;
            Decorrelate = decorrelate;
            FieldStride = fieldStride;
            CodeLengths = codeLengths;
            PictureTables = pictureTables;
        }

        public const string CodecId = "huffyuv";
        public int Width { get; }
        public int Height { get; }
        public int CodedBits { get; }
        public HuffYuvPredictor Predictor { get; }
        public bool Decorrelate { get; }
        /// <summary>Distance between rows for vertical prediction. This does not specify field presentation order.</summary>
        public int FieldStride { get; }
        /// <summary>Encoded code lengths for the three Huffman tables. An empty value indicates the classic tables.</summary>
        public ReadOnlyMemory<byte> CodeLengths { get; }
        /// <summary>Each packet begins with its own Huffman length tables.</summary>
        public bool PictureTables { get; }
        public VideoPixelFormat PixelFormat => CodedBits switch
        {
            12 => VideoPixelFormat.Yuv420P8,
            16 => VideoPixelFormat.Yuv422P8,
            24 or 32 => VideoPixelFormat.Rgba32,
            _ => throw new InvalidOperationException("The HuffYUV pixel format is invalid."),
        };

        public static bool IsBitmapCompression(uint value) => value is UpperFourCc or LowerFourCc;

        public static HuffYuvConfiguration Read(ReadOnlyMemory<byte> configuration)
        {
            ReadOnlySpan<byte> bytes = configuration.Span;
            if (!BitmapInfoHeader.TryRead(bytes, out BitmapInfoHeader header) ||
                (!IsBitmapCompression(header.Compression) && !FfvHuffConfiguration.IsBitmapCompression(header.Compression)) ||
                header.Width <= 0 || header.Height <= 0 || header.Planes != 1)
            {
                throw new InvalidDataException("The HuffYUV bitmap header is invalid.");
            }
            int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]);
            bool ffvHuff = FfvHuffConfiguration.IsBitmapCompression(header.Compression);
            int legacyMethod = ffvHuff && bitCount == 12 ? 0 : bitCount & 7;
            int codedBits = ffvHuff && bitCount == 12 ? 12 : bitCount & ~7;
            int fieldStride = header.Height > 288 ? 2 : 1;
            ReadOnlySpan<byte> extra = bytes[BitmapInfoHeader.Size..];
            HuffYuvPredictor predictor;
            bool decorrelate;
            bool pictureTables = false;
            ReadOnlyMemory<byte> lengths = default;
            if (extra.IsEmpty || legacyMethod != 0)
            {
                if (ffvHuff)
                {
                    throw new InvalidDataException("FFVHUFF requires an explicit Huffman configuration.");
                }
                (predictor, decorrelate) = legacyMethod switch
                {
                    0 or 1 => (HuffYuvPredictor.Left, false),
                    2 => (HuffYuvPredictor.Left, true),
                    3 => (HuffYuvPredictor.Gradient, codedBits >= 24),
                    4 => (HuffYuvPredictor.Median, false),
                    _ => throw new NotSupportedException("The classic HuffYUV predictor is not recognized."),
                };
            }
            else
            {
                if (extra.Length <= 4)
                {
                    throw new InvalidDataException("The HuffYUV code-length tables are missing.");
                }
                pictureTables = (extra[2] & 0x40) != 0;
                if (extra[3] != 0 || (pictureTables && !ffvHuff))
                {
                    throw new NotSupportedException("This HuffYUV table configuration is not supported.");
                }
                predictor = (extra[0] & 63) switch
                {
                    0 => HuffYuvPredictor.Left,
                    1 => HuffYuvPredictor.Gradient,
                    2 => HuffYuvPredictor.Median,
                    _ => throw new NotSupportedException("The HuffYUV predictor is not recognized."),
                };
                decorrelate = (extra[0] & 64) != 0;
                codedBits = extra[1] == 0 ? codedBits : extra[1];
                fieldStride = (extra[2] & 0x30) switch
                {
                    0 => fieldStride,
                    0x10 => 2,
                    0x20 => 1,
                    _ => throw new InvalidDataException("The HuffYUV field flag is reserved."),
                };
                lengths = configuration[(BitmapInfoHeader.Size + 4)..];
            }
            switch (codedBits)
            {
                case 12 or 16 when (header.Width & 1) != 0:
                case 12 or 16 when predictor == HuffYuvPredictor.Median && (header.Width & 3) != 0:
                    throw new InvalidDataException("The coded HuffYUV width is invalid for the selected predictor.");
                case 12 when !ffvHuff:
                    throw new NotSupportedException("HuffYUV 4:2:0 requires the FFVHUFF variant.");
                case 12 when (header.Height & 1) != 0 || (predictor == HuffYuvPredictor.Median && header.Height / 2 <= fieldStride):
                    throw new InvalidDataException("The FFVHUFF 4:2:0 height is invalid for the selected predictor.");
                case 24 or 32 when predictor == HuffYuvPredictor.Median:
                    throw new NotSupportedException("HuffYUV median prediction requires YUV 4:2:2.");
                case 12 or 16 or 24 or 32:
                    return new(header.Width, header.Height, codedBits, predictor, decorrelate, fieldStride, lengths, pictureTables);
                default:
                    throw new NotSupportedException("This HuffYUV sample layout is not supported.");
            }
        }
    }
}
