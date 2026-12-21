// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class Mp2IndexedReader : IIndexedPrerollReader, IIndexedPacketTimingReader, IContainerStreamMetadataProvider
    {
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly List<long> boundaries;
        private readonly Mp2FrameHeader opening;
        private readonly TimeBase clock;
        private readonly MediaDuration duration;
        private int cursor;
        private int busy;
        private bool disposed;

        private Mp2IndexedReader(IRandomAccessByteSource source, MediaBufferAllocator allocator, List<long> boundaries,
            Mp2FrameHeader opening, ReadOnlySpan<byte> configuration)
        {
            this.source = source;
            this.allocator = allocator;
            this.boundaries = boundaries;
            this.opening = opening;
            clock = new(1, opening.SampleRate);
            duration = new(Mp2FrameHeader.SamplesPerFrame, clock);
            MediaDuration indexed = new(Count * duration.Value, clock);
            Streams = Mp2Track.CreateElementaryStream(opening, configuration, StreamFormats.Mp2, indexed);
            Info = new("mp2", null, null, [new(0, packetIndex: new(Count, boundaries[^1], indexed))], null, null, indexed);
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }
        private long Count => boundaries.Count - 1L;

        public static async ValueTask<Mp2IndexedReader> OpenAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            long length, CancellationToken cancellationToken)
        {
            byte[] configuration = new byte[Mp2FrameHeader.HeaderBytes];
            await source.ReadRequiredAtAsync(0, configuration, cancellationToken).ConfigureAwait(false);
            Mp2FrameHeader opening = Mp2FrameHeader.Read(configuration);
            Mp2FrameHeader header = opening;
            using WritableMediaBuffer scratch = allocator.Allocate(Mp2FrameHeader.HeaderBytes);
            List<long> boundaries = [0];
            long end = 0;
            while (true)
            {
                if (!opening.MatchesStream(header))
                {
                    throw new NotSupportedException("Layer II sampling format changes require a new stream.");
                }
                end = checked(end + header.FrameBytes);
                if (end > length)
                {
                    throw new InvalidDataException("The Layer II frame extends beyond the source.");
                }
                boundaries.Add(end);
                if (end == length)
                {
                    break;
                }
                await source.ReadRequiredAtAsync(end, scratch.Memory, cancellationToken).ConfigureAwait(false);
                header = Mp2FrameHeader.Read(scratch.Span);
            }
            return new(source, allocator, boundaries, opening, configuration);
        }

        public StreamMetadata GetStreamMetadata(int streamIndex)
        {
            RequireStream(streamIndex);
            return Mp2Track.CreateMetadata(opening);
        }

        public long GetPacketCount(int streamIndex)
        {
            RequireStream(streamIndex);
            return Count;
        }

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default)
        {
            RequireStream(streamIndex);
            target.TimeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, Count);
            cancellationToken.ThrowIfCancellationRequested();
            if (beforePacketIndex == 0)
            {
                return null;
            }
            long index = beforePacketIndex - 1;
            if (target.CompareTo(Timestamp(index)) < 0)
            {
                index = target.Value <= 0 ? 0 : target.Rescale(clock, TimestampRounding.Floor).Value / duration.Value;
            }
            return new(0, index, Timestamp(index));
        }

        public ContainerSeekPoint GetPrerollStart(int streamIndex, long outputPacketIndex, int minimumPrecedingPackets,
            CancellationToken cancellationToken = default)
        {
            RequirePacket(streamIndex, outputPacketIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(minimumPrecedingPackets);
            cancellationToken.ThrowIfCancellationRequested();
            long start = Math.Max(0, outputPacketIndex - minimumPrecedingPackets);
            return new(0, start, Timestamp(start));
        }

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            RequirePacket(streamIndex, packetIndex);
            cancellationToken.ThrowIfCancellationRequested();
            MediaTimestamp timestamp = Timestamp(packetIndex);
            return new(timestamp, timestamp, duration, null);
        }

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequirePacket(streamIndex, packetIndex);
                return await ReadCoreAsync((int)packetIndex, cancellationToken).ConfigureAwait(false);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireStream(0);
                cancellationToken.ThrowIfCancellationRequested();
                if (cursor == Count) { return null; }
                MediaPacket result = await ReadCoreAsync(cursor, cancellationToken).ConfigureAwait(false);
                cursor++;
                return result;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask<MediaPacket> ReadCoreAsync(int index, CancellationToken cancellationToken)
        {
            long position = boundaries[index];
            int length = (int)(boundaries[index + 1] - position);
            using WritableMediaBuffer writable = allocator.Allocate(length);
            await source.ReadRequiredAtAsync(position, writable.Memory, cancellationToken).ConfigureAwait(false);
            using MediaBuffer data = writable.Publish();
            MediaTimestamp timestamp = Timestamp(index);
            return new(0, data, timestamp, timestamp, duration);
        }

        private MediaTimestamp Timestamp(long index) => new(index * duration.Value, clock);

        private void RequireStream(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNotEqual(streamIndex, 0);
        }

        private void RequirePacket(int streamIndex, long index)
        {
            RequireStream(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try { disposed = true; }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent Layer II reader operations are not supported.");
            }
        }
    }
}
