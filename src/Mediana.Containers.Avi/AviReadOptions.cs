// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Avi
{
    public record AviReadOptions
    {
        /// <summary>Controls whether AVI may use its timing for constant-clock MPEG-4 Visual I/P streams.</summary>
        public MediaValidationMode ValidationMode { get; init; } = MediaValidationMode.Strict;
        /// <summary>Receives a diagnostic for each recovered stream.</summary>
        public Action<string>? WarningHandler { get; init; }
    }
}
