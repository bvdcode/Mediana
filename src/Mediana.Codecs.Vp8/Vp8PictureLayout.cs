// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Vp8
{
    internal readonly record struct Vp8PictureLayout
    {
        public Vp8PictureLayout(int width, int height)
        {
            Width = width;
            Height = height;
            int columns = (width + 15) / 16;
            int rows = (height + 15) / 16;
            Stride = checked(columns * 16);
            LumaBytes = checked(Stride * rows * 16);
            SegmentCount = checked(rows * columns);
        }

        public int Width { get; }
        public int Height { get; }
        public int Stride { get; }
        public int LumaBytes { get; }
        public int SegmentCount { get; }
        public int ChromaBytes => LumaBytes / 4;
        public int ColorBytes => checked(LumaBytes + 2 * ChromaBytes);

        public PlaneLayout[] CreatePlanes(bool hasAlpha)
        {
            int chromaWidth = (Width + 1) / 2;
            int chromaHeight = (Height + 1) / 2;
            PlaneLayout y = new(0, Stride, Width, Height);
            PlaneLayout u = new(LumaBytes, Stride / 2, chromaWidth, chromaHeight);
            PlaneLayout v = new(LumaBytes + ChromaBytes, Stride / 2, chromaWidth, chromaHeight);
            return hasAlpha ? [y, u, v, new(ColorBytes, Stride, Width, Height)] : [y, u, v];
        }
    }
}
