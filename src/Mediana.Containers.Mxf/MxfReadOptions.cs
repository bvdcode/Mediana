// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    public record MxfReadOptions
    {
        /// <summary>Combine nearby AVC headers in clip-wrapped OP-Atom tracks. Reduces requests on
        /// high-latency sources at the cost of transferring intervening data. Disabled by default.</summary>
        public bool CoalesceAvcHeaders { get; init; }
    }
}
