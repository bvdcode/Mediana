// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Matroska
{
    public record MatroskaReadOptions
    {
        public MediaValidationMode ValidationMode { get; init; }
        /// <summary>Use stored-order reading without building an index even for a seekable source opened by the factory.</summary>
        public bool Sequential { get; init; }

        public int MaxHeaderBytes { get; init; } = int.MaxValue;
        /// <summary>Aggregate Info/Tracks payloads and attachment declarations, excluding FileData bytes.</summary>
        public int MaxMetadataBytes { get; init; } = int.MaxValue;
        public int MaxIndexBytes { get; init; } = int.MaxValue;
        public int MaxCodecConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxTotalCodecConfigurationBytes { get; init; } = int.MaxValue;
        public int MaxTracks { get; init; } = int.MaxValue;
        public int MaxAttachments { get; init; } = int.MaxValue;
        /// <summary>Maximum bytes returned by one attachment read. Larger files can still be indexed.</summary>
        public int MaxAttachmentBytes { get; init; } = int.MaxValue;
        public int MaxTextBytes { get; init; } = int.MaxValue;
        /// <summary>Maximum elements visited by each metadata or indexing pass.</summary>
        public int MaxElements { get; init; } = int.MaxValue;
        public int MaxBlocks { get; init; } = int.MaxValue;
        public long MaxPacketsPerTrack { get; init; } = long.MaxValue;
        public int MaxBlockHeaderBytes { get; init; } = int.MaxValue;
        public int MaxFrameBytes { get; init; } = int.MaxValue;
        /// <summary>Also verify Segment, Cluster and attachment CRCs, which reads their complete payloads.
        /// EBML header and parsed Info/Tracks metadata CRCs are always checked.</summary>
        public bool VerifyMediaChecksums { get; init; }
        /// <summary>Accepts an all-zero suffix outside the declared Segment boundary.</summary>
        public bool AllowTrailingZeroPadding { get => ValidationMode.AllowsRecovery() && field; init; } = true;
        /// <summary>Receives diagnostics when an enabled compatibility rule is applied.</summary>
        public Action<string>? WarningHandler { get; init; }

        internal MatroskaIndexOptions IndexOptions => new(MaxIndexBytes, MaxBlocks, MaxPacketsPerTrack,
            MaxBlockHeaderBytes, MaxFrameBytes, VerifyMediaChecksums, ValidationMode, WarningHandler);
        internal MatroskaMetadataLimits MetadataLimits => new(MaxTracks, MaxTextBytes, MaxElements);

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHeaderBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxCodecConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTotalCodecConfigurationBytes);
            ArgumentOutOfRangeException.ThrowIfNegative(MaxAttachments);
            ArgumentOutOfRangeException.ThrowIfNegative(MaxAttachmentBytes);
            IndexOptions.Validate();
            MetadataLimits.Validate();
        }
    }
}
