// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Formats.Riff;

namespace Mediana.Formats.Video
{
    /// <summary>Lagarith dimensions and nominal RGB precision from its AVI bitmap header.</summary>
    public readonly record struct LagarithConfiguration(int Width, int Height, int NominalBitsPerPixel)
    {
        public const string CodecId = "lagarith";
        private const uint Lags = 0x5347414c;

        public static bool IsBitmapCompression(uint compression) => compression == Lags;

        public static LagarithConfiguration Read(ReadOnlySpan<byte> configuration)
        {
            if (!BitmapInfoHeader.TryRead(configuration, out BitmapInfoHeader header) ||
                !IsBitmapCompression(header.Compression) || header.Width <= 0 || header.Height <= 0 || header.Planes != 1)
            {
                throw new InvalidDataException("The Lagarith bitmap configuration is invalid.");
            }
            int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(configuration[14..]);
            return new(header.Width, header.Height, bitCount);
        }
    }
}
