// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264MacroblockRows(int Luma, int LumaStride, int Chroma, int ChromaStride)
    {
        public static H264MacroblockRows At(H264Picture picture, int x, int y)
        {
            int row = y;
            int step = 1;
            if (picture.Layout.MacroblockAdaptiveFrameField)
            {
                (row, step) = picture.Grid.PixelRow(picture.Grid.Address(x, y), y, 16);
            }

            int bytes = picture.SampleBytes;
            int luma = (row * picture.Width + x) * bytes;
            int columns = picture.Width / picture.ChromaHorizontalScale;
            // Subsample within the field, preserving the parity of the first row.
            int chromaRow = (row & ~1) / picture.ChromaVerticalScale + (row & 1);
            int chroma = (chromaRow * columns + x / picture.ChromaHorizontalScale) * bytes;
            return new(luma, picture.Width * step * bytes, chroma, columns * step * bytes);
        }
    }
}
