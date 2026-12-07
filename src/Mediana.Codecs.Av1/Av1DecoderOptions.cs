// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    public class Av1DecoderOptions
    {
        /// <summary>Zero-based operating point selected in each sequence header.</summary>
        public int OperatingPointIndex { get; init; }

        /// <summary>Returns shown pictures in increasing spatial-layer order within each temporal unit.
        /// The default returns only the last shown picture. Pictures retain the input packet's timing.</summary>
        public bool OutputAllSpatialLayers { get; init; }
    }
}
