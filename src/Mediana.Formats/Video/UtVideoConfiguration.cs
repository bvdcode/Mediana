// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Video;
using Mediana.Formats.Riff;

namespace Mediana.Formats.Video
{
    /// <summary>Configuration of an eight-bit, Huffman-coded Ut Video stream.</summary>
    public readonly record struct UtVideoConfiguration(int Width, int Height, int Bands, bool FieldPrediction,
        PlanarVideoPixelFormat PixelFormat, MatrixCoefficients Matrix)
    {
        private const uint Rgb = 0x47524c55;
        private const uint Rgba = 0x41524c55;
        private const uint Yuv420 = 0x30594c55;
        private const uint Yuv422 = 0x32594c55;
        private const uint Yuv444 = 0x34594c55;
        private const uint Hd420 = 0x30484c55;
        private const uint Hd422 = 0x32484c55;
        private const uint Hd444 = 0x34484c55;
        private const uint SupportedFlagBits = 0xff000801;

        public const string CodecId = "utvideo";
        public const int FrameInfoSize = sizeof(uint);

        public static bool IsBitmapCompression(uint compression) =>
            compression is Rgb or Rgba or Yuv420 or Yuv422 or Yuv444 or Hd420 or Hd422 or Hd444;

        public static UtVideoConfiguration Read(ReadOnlySpan<byte> configuration)
        {
            if (!BitmapInfoHeader.TryRead(configuration, out BitmapInfoHeader header) ||
                header.Width <= 0 || header.Height <= 0 || header.Planes != 1 ||
                configuration.Length < BitmapInfoHeader.Size + 16)
            {
                throw new InvalidDataException("The Ut Video bitmap configuration is incomplete or invalid.");
            }
            ReadOnlySpan<byte> extra = configuration[BitmapInfoHeader.Size..];
            uint footerSize = BinaryPrimitives.ReadUInt32LittleEndian(extra[8..]);
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(extra[12..]);
            if (footerSize != FrameInfoSize || (flags & ~SupportedFlagBits) != 0 || (flags & 1) == 0)
            {
                throw new NotSupportedException("This Ut Video frame layout or entropy coding is not supported.");
            }

            (VideoPixelFormat format, MatrixCoefficients matrix) = header.Compression switch
            {
                Rgb => (VideoPixelFormat.GbrP8, MatrixCoefficients.Rgb),
                Rgba => (VideoPixelFormat.GbraP8, MatrixCoefficients.Rgb),
                Yuv420 => (VideoPixelFormat.Yuv420P8, MatrixCoefficients.Bt601),
                Yuv422 => (VideoPixelFormat.Yuv422P8, MatrixCoefficients.Bt601),
                Yuv444 => (VideoPixelFormat.Yuv444P8, MatrixCoefficients.Bt601),
                Hd420 => (VideoPixelFormat.Yuv420P8, MatrixCoefficients.Bt709),
                Hd422 => (VideoPixelFormat.Yuv422P8, MatrixCoefficients.Bt709),
                Hd444 => (VideoPixelFormat.Yuv444P8, MatrixCoefficients.Bt709),
                _ => throw new NotSupportedException("This Ut Video bitmap compression is not supported."),
            };
            PlanarVideoPixelFormat planar = (PlanarVideoPixelFormat)format;
            bool fieldPrediction = (flags & 0x800) != 0;
            int rowsPerBandUnit = planar.VerticalSubsampling * (fieldPrediction ? 2 : 1);
            if (header.Width % planar.HorizontalSubsampling != 0 || header.Height % rowsPerBandUnit != 0)
            {
                throw new InvalidDataException("The Ut Video dimensions disagree with its sample geometry.");
            }
            return new(header.Width, header.Height, (int)(flags >> 24) + 1, fieldPrediction, planar, matrix);
        }
    }
}
