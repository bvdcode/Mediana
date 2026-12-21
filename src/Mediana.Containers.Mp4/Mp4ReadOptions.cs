// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Mp4
{
    public record Mp4ReadOptions
    {
        public MediaValidationMode ValidationMode { get; init; }

        public Action<string>? WarningHandler { get; init; }

        public Mp4TimestampMode TimestampMode { get; init; } = Mp4TimestampMode.Media;
        /// <summary>Report movie clocks during metadata inspection. Tracks without a linear mapping
        /// retain their native declarations and expose a presentation restriction.</summary>
        public bool ProbeMovieTimeline { get; init; }
        public int MaxMetadataBytes { get; init; } = int.MaxValue;
        public int MaxCodecConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxMetadataValues { get; init; } = int.MaxValue;
        public int MaxMetadataTextBytes { get; init; } = int.MaxValue;
        public int MaxBoxes { get; init; } = int.MaxValue;
        public int MaxTracks { get; init; } = int.MaxValue;
        public int MaxSamplesPerTrack { get; init; } = int.MaxValue;
        public int MaxEditsPerTrack { get; init; } = int.MaxValue;

        internal void Validate()
        {
            _ = ValidationMode.AllowsRecovery();
            if (!Enum.IsDefined(TimestampMode))
            {
                throw new ArgumentOutOfRangeException(nameof(TimestampMode));
            }
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCodecConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataValues);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataTextBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxBoxes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTracks);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxSamplesPerTrack);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxEditsPerTrack);
        }
    }
}
