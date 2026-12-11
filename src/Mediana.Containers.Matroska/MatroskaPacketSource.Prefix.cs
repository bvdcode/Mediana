// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaPacketSource
    {
        public async ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken token)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                MatroskaPacketAddress address = index.Locate(streamIndex, packetIndex);
                MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
                if (UnsupportedPacketSemantics(block, index.GetExtensions(address.BlockIndex)) is not null)
                {
                    return null;
                }
                MatroskaFrameRange frame = await ReadFrameRangeAsync(address, block, token).ConfigureAwait(false);
                return frame.Length;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<int> ReadRangeAtAsync(int streamIndex, long packetIndex, int offset, Memory<byte> destination,
            CancellationToken token)
        {
            Enter();
            try
            {
                MatroskaFrameRange frame = await LocateFrameAsync(streamIndex, packetIndex, token).ConfigureAwait(false);
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, frame.Length);
                int count = Math.Min(destination.Length, frame.Length - offset);
                long start = checked(frame.Offset + offset);
                int copied = blocks.CopyBufferedPrefix(start, destination.Span[..count]);
                await source.ReadExactlyAtAsync(checked(start + copied), destination[copied..count], token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return count;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private ValueTask<MatroskaFrameRange> LocateFrameAsync(int streamIndex, long packetIndex, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            MatroskaPacketAddress address = index.Locate(streamIndex, packetIndex);
            return ReadFrameRangeAsync(address, index.GetBlock(address.BlockIndex), token);
        }

        private async ValueTask<MatroskaFrameRange> ReadFrameRangeAsync(MatroskaPacketAddress address,
            MatroskaIndexedBlock block, CancellationToken token)
        {
            if (cachedBlock != address.BlockIndex)
            {
                cachedBlock = -1;
                MatroskaBlockHeader header = await blocks.ReadAsync(block.Element, token).ConfigureAwait(false);
                if (header.TrackNumber != tracks[block.StreamIndex].Number || header.FrameCount != block.FrameCount ||
                    header.RelativeTimestamp != block.RelativeTimestamp || header.Flags != block.Flags)
                {
                    throw new InvalidDataException("The Matroska block no longer matches its index.");
                }
                cachedBlock = address.BlockIndex;
            }
            return blocks.GetFrame(address.FrameIndex);
        }
    }
}
