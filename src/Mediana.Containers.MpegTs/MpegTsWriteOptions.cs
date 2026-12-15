// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Limits and common timeline shift for a single-program transport stream.</summary>
    public class MpegTsWriteOptions
    {
        /// <summary>Hard byte limit across all transport packets emitted by one writer, including PSI and PCR.</summary>
        public long? MaximumOutputBytes { get; init; }
        public int MaximumPacketBytes { get; init; } = int.MaxValue - MpegTsWriter.MaximumPesHeaderBytes;
        public int MaximumConfigurationBytes { get; init; } = int.MaxValue;
        /// <summary>Added to all PTS/DTS. The default one second accommodates ordinary decoder priming.</summary>
        public MediaDuration TimestampOffset { get; init; } = new(1, new TimeBase(1, 1));
        public MediaDuration MaximumTimestampGap { get; init; } = new(long.MaxValue, MpegTsWriter.Clock);

        internal void Validate()
        {
            if (MaximumOutputBytes is < MpegTsPacket.Size)
            {
                throw new ArgumentOutOfRangeException(nameof(MaximumOutputBytes));
            }
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumPacketBytes);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumPacketBytes, int.MaxValue - MpegTsWriter.MaximumPesHeaderBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumConfigurationBytes);
            TimestampOffset.TimeBase.Validate();
            MaximumTimestampGap.TimeBase.Validate();
            if (MaximumTimestampGap.Value == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(MaximumTimestampGap));
            }
        }
    }
}
