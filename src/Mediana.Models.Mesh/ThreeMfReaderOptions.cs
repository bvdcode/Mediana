// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Drawing;
using System;

namespace Mediana.Models.Mesh
{
    /// <summary>Resource limits for 3MF ZIP/XML loading and component expansion.</summary>
    public class ThreeMfReaderOptions
    {
        /// <summary>Gets the compressed input byte limit.</summary>
        public int MaxInputBytes { get; init; } = Array.MaxLength;
        /// <summary>Gets the total declared and read uncompressed byte limit.</summary>
        public int MaxUncompressedBytes { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum uncompressed size of one part.</summary>
        public int MaxPartBytes { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum embedded thumbnail size.</summary>
        public int MaxThumbnailBytes { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum ZIP entry count.</summary>
        public int MaxArchiveEntries { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum object resource count across model parts.</summary>
        public int MaxObjectCount { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum stored and expanded vertex count.</summary>
        public int MaxVertexCount { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum stored and expanded triangle count.</summary>
        public int MaxTriangleCount { get; init; } = Array.MaxLength / 3;
        /// <summary>Gets the maximum component nesting depth.</summary>
        public int MaxComponentDepth { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum number of visited instances during assembly expansion.</summary>
        public int MaxInstanceCount { get; init; } = int.MaxValue;

        /// <summary>Gets the maximum XML element nesting depth.</summary>
        public int MaxXmlDepth { get; init; } = int.MaxValue;
        /// <summary>Gets the cumulative parsed XML element limit.</summary>
        public int MaxXmlElements { get; init; } = int.MaxValue;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxInputBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxXmlDepth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxXmlElements);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxUncompressedBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPartBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxThumbnailBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxArchiveEntries);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxObjectCount);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxVertexCount);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTriangleCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaxTriangleCount, Array.MaxLength / 3);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxComponentDepth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxInstanceCount);
        }
    }
}
