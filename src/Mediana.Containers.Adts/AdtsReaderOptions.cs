// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;

namespace Mediana.Containers.Adts
{
    public class AdtsReaderOptions
    {
        /// <summary>Transport framing preserves every block in an ADTS frame. Raw projection requires exactly one block.</summary>
        public AdtsPacketFraming PacketFraming { get; init; } = AdtsPacketFraming.TransportFrame;

        public int MaxMetadataBytes { get; init; } = int.MaxValue;
        public int MaxMetadataFrames { get; init; } = int.MaxValue;
        public int MaxTextBytes { get; init; } = int.MaxValue;
        public int MaxPictures { get; init; } = int.MaxValue;

        internal Id3ReadLimits MetadataLimits => new(MaxMetadataBytes, MaxMetadataFrames, MaxTextBytes, MaxPictures);

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxMetadataFrames);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxTextBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxPictures);
            if (!Enum.IsDefined(PacketFraming))
            {
                throw new ArgumentOutOfRangeException(nameof(PacketFraming));
            }
        }
    }
}
