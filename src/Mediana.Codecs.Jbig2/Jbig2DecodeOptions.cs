// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Mediana.Codecs.Jbig2
{
    /// <summary>Resource limits applied before allocating or decoding untrusted JBIG2 content.</summary>
    public class Jbig2DecodeOptions
    {
        /// <summary>Maximum combined size of the image and global streams.</summary>
        public int MaximumEncodedBytes { get; init; } = int.MaxValue;
        /// <summary>Maximum pixels in an individual bitmap.</summary>
        public int MaximumPixels { get; init; } = int.MaxValue;
        /// <summary>Maximum cumulative bitmap and context allocations.</summary>
        public long MaximumWorkingBytes { get; init; } = long.MaxValue;
        /// <summary>Maximum cumulative decoded or composed pixels, including intermediate images.</summary>
        public long MaximumDecodedPixels { get; init; } = long.MaxValue;
        /// <summary>Maximum segment count across both streams.</summary>
        public int MaximumSegments { get; init; } = int.MaxValue;
        /// <summary>Maximum symbols in a dictionary.</summary>
        public int MaximumSymbols { get; init; } = int.MaxValue;
        /// <summary>Maximum symbol placements or integer runs in a region.</summary>
        public int MaximumInstances { get; init; } = int.MaxValue;
        /// <summary>Maximum decoded page count.</summary>
        public int MaximumPages { get; init; } = int.MaxValue;
        /// <summary>Optional required width, checked before allocating each page.</summary>
        public int? ExpectedWidth { get; init; }
        /// <summary>Optional required height, checked before allocating each page.</summary>
        public int? ExpectedHeight { get; init; }
    }
}
