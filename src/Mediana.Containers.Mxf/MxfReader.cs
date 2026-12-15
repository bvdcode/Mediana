// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfReader(IRandomAccessByteSource source, MediaBufferAllocator allocator, MxfTrack[] tracks,
        IReadOnlyList<EncodedStreamInfo> streams, ContainerInfo info) : IIndexedPacketTimingReader,
        IIndexedPacketRangeReader, IIndexedPresentationTimingReader, IContainerStreamMetadataProvider
    {
        private int busy;
        private bool disposed;

        public ContainerInfo Info => info;
        public IReadOnlyList<EncodedStreamInfo> Streams => streams;
        public long GetPacketCount(int streamIndex) => Track(streamIndex).Packets.Count;
        public StreamMetadata? GetStreamMetadata(int streamIndex) => Track(streamIndex).Essence.Metadata;

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Track(streamIndex).Timing(packetIndex);
        }

        public MediaDuration? GetPresentationDuration(int streamIndex, long packetIndex, CancellationToken cancellationToken = default) =>
            GetPacketTiming(streamIndex, packetIndex, cancellationToken).Duration;

        public ValueTask<int?> GetPacketSizeAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<int?>(Track(streamIndex).Packets[packetIndex].Length);
        }

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MxfTrack track = Track(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, track.Packets.Count);
            if (beforePacketIndex == 0) { return null; }
            long start = 0;
            long end = beforePacketIndex;
            while (start + 1 < end)
            {
                long middle = start + (end - start) / 2;
                MediaTimestamp decode = track.Timing(middle).DecodeTime!.Value;
                if (decode.CompareTo(target) > 0) { end = middle; }
                else { start = middle; }
            }
            for (long i = start; i >= 0; i--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                MxfPacket packet = track.Packets[i];
                MediaTimestamp time = new(packet.Presentation, track.Essence.Clock);
                if (i == 0 || packet.Key && time.CompareTo(target) <= 0)
                {
                    return new(streamIndex, i, time);
                }
            }
            return null;
        }

        public ValueTask<int> ReadPacketPrefixAtAsync(int streamIndex, long packetIndex, Memory<byte> destination,
            CancellationToken cancellationToken = default) =>
            ReadPacketRangeAtAsync(streamIndex, packetIndex, 0, destination, cancellationToken);

        public async ValueTask<int> ReadPacketRangeAtAsync(int streamIndex, long packetIndex, int offset,
            Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                MxfTrack track = Track(streamIndex);
                MxfPacket packet = track.Packets[packetIndex];
                ArgumentOutOfRangeException.ThrowIfNegative(offset);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, packet.Length);
                int size = Math.Min(packet.Length - offset, destination.Length);
                if (size > 0)
                {
                    await ReadAsync(track, packet, offset, destination[..size], cancellationToken).ConfigureAwait(false);
                }
                return size;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                int selected = -1;
                long first = long.MaxValue;
                for (int i = 0; i < tracks.Length; i++)
                {
                    MxfTrack track = tracks[i];
                    if (track.Cursor == track.Packets.Count) { continue; }
                    long offset = track.Packets[track.Cursor].Offset;
                    if (offset < first)
                    {
                        first = offset;
                        selected = i;
                    }
                }
                if (selected < 0) { return null; }
                MxfTrack next = tracks[selected];
                MediaPacket result = await PacketAsync(selected, next.Cursor, cancellationToken).ConfigureAwait(false);
                next.Cursor++;
                return result;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try { return await PacketAsync(streamIndex, packetIndex, cancellationToken).ConfigureAwait(false); }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask<MediaPacket> PacketAsync(int streamIndex, long position, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            MxfTrack track = Track(streamIndex);
            MxfPacket packet = track.Packets[position];
            ContainerPacketTiming timing = track.Timing(position);
            using WritableMediaBuffer output = allocator.AllocateForOverwrite(packet.Length);
            await ReadAsync(track, packet, 0, output.Memory, token).ConfigureAwait(false);
            using MediaBuffer payload = output.Publish();
            return new(streamIndex, payload, timing.PresentationTime, timing.DecodeTime, timing.Duration, packet.Key);
        }

        private ValueTask ReadAsync(MxfTrack track, MxfPacket packet, int offset, Memory<byte> destination, CancellationToken token)
        {
            if (track.Essence.IsD10Sound)
            {
                return MxfD10Audio.ReadAsync(source, allocator, (PcmSampleBlockFormat)track.Essence.Format,
                    packet, offset, destination, token);
            }
            return source.ReadExactlyAtAsync(packet.Offset + offset, destination, token);
        }

        private MxfTrack Track(int index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, tracks.Length);
            return tracks[index];
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent MXF reads are not supported.");
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    foreach (MxfTrack track in tracks) { track.Dispose(); }
                }
                return ValueTask.CompletedTask;
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
