// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;
using System.Threading;

namespace Mediana.Codecs.Jpeg2000
{
    /// <summary>Bounds input, image size, packet count and cumulative decoder allocations.</summary>
    public class Jpeg2000DecodeOptions
    {
        /// <summary>Gets or sets the maximum encoded input size.</summary>
        public int MaximumEncodedBytes { get; init; } = int.MaxValue;
        /// <summary>Gets or sets the maximum reference-grid pixel count.</summary>
        public int MaximumPixels { get; init; } = int.MaxValue;
        /// <summary>Gets or sets the cumulative working allocation budget.</summary>
        public long MaximumWorkingBytes { get; init; } = long.MaxValue;
        /// <summary>Gets or sets the maximum packet count.</summary>
        public int MaximumPackets { get; init; } = int.MaxValue;
        /// <summary>Gets or sets an optional required width, validated before sample buffers are allocated.</summary>
        public int? ExpectedWidth { get; init; }
        /// <summary>Gets or sets an optional required height, validated before sample buffers are allocated.</summary>
        public int? ExpectedHeight { get; init; }
    }
}
