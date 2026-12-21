// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaPacketSource
    {
        public int? GetPacketSize(int streamIndex, long packetIndex, CancellationToken token)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                MatroskaPacketAddress address = index.Locate(streamIndex, packetIndex);
                MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
                if (UnsupportedPacketSemantics(block, index.GetExtensions(block)) is not null)
                {
                    return null;
                }
                return index.GetFrame(block, address.FrameIndex).Length;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<int> ReadRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken token)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                MatroskaFrameRange frame = index.GetFrame(index.Locate(streamIndex, packetIndex));
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, frame.Length);
                int count = Math.Min(destination.Length, frame.Length - offset);
                long start = checked(frame.Offset + offset);
                await source.ReadRequiredAtAsync(start, destination[..count], token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return count;
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
