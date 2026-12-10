// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.Hevc
{
    /// <summary>HEVC input limits and validation policy. Output/reference pixels and motion storage use the supplied allocator.</summary>
    public record HevcDecoderOptions
    {
        public int MaxPicturePixels { get; init; } = int.MaxValue;
        public int MaxConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxNalsPerPacket { get; init; } = int.MaxValue;
        /// <summary>Strict by default. Compatible mode accepts supported legacy parameter declarations.</summary>
        public MediaValidationMode ValidationMode { get; init; } = MediaValidationMode.Strict;
        /// <summary>Called once per diagnostic category when decoding uses recovered parameters or encounters additional layers.</summary>
        public Action<string>? WarningHandler { get; init; }

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPicturePixels);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxNalsPerPacket);
            if (!Enum.IsDefined(ValidationMode)) { throw new ArgumentOutOfRangeException(nameof(ValidationMode)); }
        }
    }
}
