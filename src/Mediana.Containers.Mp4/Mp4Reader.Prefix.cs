// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Mp4
{
    public partial class Mp4Reader : IIndexedPacketRangeReader
    {
        /// <summary>Reads only the requested prefix of an indexed sample without moving sequential cursors.</summary>
        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination,
            CancellationToken cancellationToken = default) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, cancellationToken);

        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try { return ValueTask.FromResult<int?>(LocateRangeSample(streamIndex, packetIndex, cancellationToken).Size); }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                Mp4SampleLocation location = LocateRangeSample(streamIndex, packetIndex, cancellationToken);
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, location.Size);
                int length = Math.Min(destination.Length, location.Size - offset);
                await source.ReadRequiredAtAsync(checked(location.Offset + offset), destination[..length], cancellationToken).ConfigureAwait(false);
                return length;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private Mp4SampleLocation LocateRangeSample(int streamIndex, long packetIndex, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(packetIndex, int.MaxValue);
            cancellationToken.ThrowIfCancellationRequested();
            return Locate(streamIndex, (int)packetIndex, cancellationToken);
        }
    }
}
