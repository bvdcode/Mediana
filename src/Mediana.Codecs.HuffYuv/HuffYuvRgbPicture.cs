// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Entropy;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal static class HuffYuvRgbPicture
    {
        private const int PixelBytes = 4;
        private const uint ColorMask = 0x00ffffff;
        private const uint ByteLanes = 0x00ff00ff;

        internal static void Decode(ref WordSwappedBitReader bits, uint seed, HuffYuvConfiguration configuration,
            HuffYuvTables tables, Span<byte> pixels, int stride, CancellationToken token)
        {
            bool alpha = configuration.CodedBits == 32;
            uint left = alpha ? ReadOpeningColor(seed) : ReadOpeningColor(seed >> 8) | ~ColorMask;
            int firstRow = configuration.Height - 1;
            int rowBytes = checked(configuration.Width * PixelBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(pixels[(firstRow * stride)..], left);
            uint aboveMask = alpha ? uint.MaxValue : ColorMask;
            for (int row = firstRow; row >= 0; row--)
            {
                token.ThrowIfCancellationRequested();
                Span<byte> line = pixels.Slice(row * stride, rowBytes);
                int above = row + configuration.FieldStride;
                ReadOnlySpan<byte> reference = configuration.Predictor == HuffYuvPredictor.Gradient && above <= firstRow
                    ? pixels.Slice(above * stride, rowBytes) : [];
                for (int x = row == firstRow ? PixelBytes : 0; x < line.Length; x += PixelBytes)
                {
                    left = AddBytes(left, ReadResidual(ref bits, tables, configuration.Decorrelate, alpha));
                    uint color = reference.IsEmpty ? left :
                        AddBytes(left, BinaryPrimitives.ReadUInt32LittleEndian(reference[x..]) & aboveMask);
                    BinaryPrimitives.WriteUInt32LittleEndian(line[x..], color);
                }
            }
        }

        private static uint ReadOpeningColor(uint bgra) =>
            ((bgra & 255) << 16) | (bgra & 0xff00ff00) | ((bgra >> 16) & 255);

        private static uint ReadResidual(ref WordSwappedBitReader bits, HuffYuvTables tables, bool decorrelate, bool alpha)
        {
            byte blue, green, red;
            if (decorrelate)
            {
                green = tables.Second.Decode(ref bits);
                blue = (byte)(green + tables.First.Decode(ref bits));
                red = (byte)(green + tables.Third.Decode(ref bits));
            }
            else
            {
                blue = tables.First.Decode(ref bits);
                green = tables.Second.Decode(ref bits);
                red = tables.Third.Decode(ref bits);
            }
            uint opacity = alpha ? tables.Third.Decode(ref bits) : 0u;
            return red | ((uint)green << 8) | ((uint)blue << 16) | (opacity << 24);
        }

        private static uint AddBytes(uint left, uint right)
        {
            uint even = ((left & ByteLanes) + (right & ByteLanes)) & ByteLanes;
            uint odd = (((left >> 8) & ByteLanes) + ((right >> 8) & ByteLanes)) & ByteLanes;
            return even | (odd << 8);
        }
    }
}
