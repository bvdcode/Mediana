// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.MpegTs
{
    internal interface IMpegSystemsCursor
    {
        long Position { get; }
        IEnumerable<MpegSystemsTrack> Tracks { get; }

        /// <summary>Append completed PES packets in input order. Returns false after the final batch.</summary>
        ValueTask<bool> ReadBatchAsync(List<MpegSystemsPacket> destination, CancellationToken token);
    }
}
