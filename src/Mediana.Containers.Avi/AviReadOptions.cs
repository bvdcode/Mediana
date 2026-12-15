// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Avi
{
    public record AviReadOptions
    {
        /// <summary>Combine nearby H.264 chunk headers in one range read. Disable to avoid reading
        /// intervening packet data when transfer volume costs more than separate requests.</summary>
        public bool CoalesceAvcHeaders { get; init; } = true;

        /// <summary>Controls recovery of compatible AVI layout and timing.</summary>
        public MediaValidationMode ValidationMode { get; init; } = MediaValidationMode.Strict;
        /// <summary>Receives a diagnostic for each recovery.</summary>
        public Action<string>? WarningHandler { get; init; }
    }
}
