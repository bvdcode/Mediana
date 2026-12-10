// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    /// <summary>An owned raster-order frame and the size and count of its decoded tiles.</summary>
    public class Av1TileListFrame : IDisposable
    {
        internal Av1TileListFrame(VideoFrame frame, int tileWidth, int tileHeight, int tileCount)
        {
            Frame = frame;
            TileWidth = tileWidth;
            TileHeight = tileHeight;
            TileCount = tileCount;
        }

        public VideoFrame Frame { get; }
        public int TileWidth { get; }
        public int TileHeight { get; }
        public int TileCount { get; }

        public void Dispose() => Frame.Dispose();
    }
}
