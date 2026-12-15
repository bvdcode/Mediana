// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core.Video
{
    /// <summary>Declared picture dimensions in samples, independent of the decoded storage layout.</summary>
    public readonly record struct VideoDimensions
    {
        public VideoDimensions(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            Width = width;
            Height = height;
        }

        public int Width { get; }
        public int Height { get; }
    }
}
