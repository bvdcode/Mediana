// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.H264
{
    /// <summary>Bounds encoded header parsing. Inspection allocates no decoded picture or reference surfaces.</summary>
    public record H264MetadataOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public int MaxConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxParameterSetBytes { get; init; } = int.MaxValue;

        public Action<string>? WarningHandler { get; init; }

        internal void Validate()
        {
            _ = ValidationMode.AllowsRecovery();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxParameterSetBytes);
        }
    }
}
