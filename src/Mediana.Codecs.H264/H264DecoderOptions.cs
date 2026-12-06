// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.H264
{
    public record H264DecoderOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public int MaxPicturePixels { get; init; } = int.MaxValue;
        public int MaxConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxParameterSetBytes { get; init; } = int.MaxValue;
        public int MaxNalsPerPacket { get; init; } = int.MaxValue;
        public int MaxReferenceOperations { get; init; } = int.MaxValue;

        /// <summary>Ignore optional picture-timing hints that contradict coded picture structure or order.
        /// Presentation is inferred from the coded picture; the decoder reports the first occurrence through its warning handler.</summary>
        public bool IgnoreInconsistentPictureTiming { get => ValidationMode.AllowsRecovery() && field; init; } = true;

        internal H264HeaderLimits HeaderLimits => new(MaxPicturePixels, MaxConfigurationBytes, MaxParameterSetBytes, ValidationMode);

        internal void Validate()
        {
            _ = ValidationMode.AllowsRecovery();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPicturePixels);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxParameterSetBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxNalsPerPacket);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxReferenceOperations);
        }
    }
}
