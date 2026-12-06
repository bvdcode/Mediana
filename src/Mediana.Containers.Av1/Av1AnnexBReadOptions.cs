// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Av1
{
    public record Av1AnnexBReadOptions
    {
        /// <summary>Controls recovery of a new sequence delimited inside an Annex B temporal unit.</summary>
        public MediaValidationMode ValidationMode { get; init; } = MediaValidationMode.Strict;

        /// <summary>Receives a diagnostic for each temporal unit split at a recovered boundary.</summary>
        public Action<string>? WarningHandler { get; init; }
    }
}
