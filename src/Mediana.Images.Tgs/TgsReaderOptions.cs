// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Drawing;
using System.Collections.Generic;
using System.Text.Json;

namespace Mediana.Images.Tgs
{
    /// <summary>Bounds for TGS input, decompression and selected-frame geometry.</summary>
    public record TgsReaderOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        /// <summary>Gets whether to omit Puppet deformation effects and report a warning.</summary>
        public bool IgnorePuppetEffects { get => ValidationMode.AllowsRecovery() && field; init; } = true;
        /// <summary>Gets whether to use stored property values and keyframes without evaluating expressions,
        /// reporting a warning. Properties without stored values remain invalid.</summary>
        public bool IgnoreExpressions { get => ValidationMode.AllowsRecovery() && field; init; } = true;
        /// <summary>Gets the maximum encoded JSON/TGS input size.</summary>
        public int MaximumInputBytes { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum uncompressed JSON size.</summary>
        public int MaximumJsonBytes { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum JSON value count and expanded scene items.</summary>
        public int MaximumItems { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum JSON/precomposition nesting depth.</summary>
        public int MaximumDepth { get; init; } = int.MaxValue;
        /// <summary>Gets the maximum generated path commands per selected frame.</summary>
        public int MaximumPathCommands { get; init; } = int.MaxValue;
    }
}
