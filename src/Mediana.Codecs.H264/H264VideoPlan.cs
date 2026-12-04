// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    /// <summary>Geometry and resize bounds for the managed H.264 encoder's level.</summary>
    public record H264VideoPlan
    {
        internal H264VideoPlan(int width, int height, int maximumWidth, int maximumHeight, SampleAspectRatio? sampleAspectRatio)
        {
            Width = width;
            Height = height;
            MaximumWidth = maximumWidth;
            MaximumHeight = maximumHeight;
            SampleAspectRatio = sampleAspectRatio;
        }

        internal H264VideoPlan(string unsupportedReason) => UnsupportedReason = unsupportedReason;

        public bool IsSupported => UnsupportedReason is null;
        public string? UnsupportedReason { get; }
        public int Width { get; }
        public int Height { get; }
        public SampleAspectRatio? SampleAspectRatio { get; }
        /// <summary>Pass both maximum dimensions as resize bounds to reproduce the planned geometry.</summary>
        public int MaximumWidth { get; }
        public int MaximumHeight { get; }
    }
}
