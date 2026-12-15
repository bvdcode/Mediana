// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal partial class MpegSystemsReader : IContainerReader, IContainerStreamMetadataProvider
    {
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly List<MpegSystemsPacket> packets;
        private readonly MpegSystemsTrack[] tracks;
        private int position;
        private int busy;
        private bool disposed;

        protected MpegSystemsReader(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            MpegSystemsTrack[] tracks, List<MpegSystemsPacket> packets, ContainerInfo info)
        {
            this.source = source;
            this.allocator = allocator;
            this.packets = packets;
            packets.Sort(static (left, right) => left.Position.CompareTo(right.Position));
            this.tracks = tracks;
            Streams = Array.AsReadOnly(this.tracks.Select(track => track.Stream).ToArray());
            Info = info;
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public static async ValueTask<IContainerReader> CreateAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            string formatId, IReadOnlyCollection<MpegSystemsTrack> tracks, List<MpegSystemsPacket> packets, CancellationToken token)
        {
            MpegSystemsTrack[] ordered = tracks.OrderBy(track => track.Stream.StreamIndex).ToArray();
            await ReadOpeningAsync(source, allocator, ordered, packets, token).ConfigureAwait(false);
            return new MpegSystemsReader(source, allocator, ordered, packets,
                new ContainerInfo(formatId, streamInfo: ordered.Select(track => track.Describe())));
        }

        private static async Task ReadOpeningAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            IEnumerable<MpegSystemsTrack> tracks, List<MpegSystemsPacket> packets, CancellationToken token, MpegProgramWindow? window = null)
        {
            using WritableMediaBuffer prefix = allocator.Allocate(MpegSystemsTrack.OpeningBytes);
            foreach (MpegSystemsTrack track in tracks)
            {
                int limit = track.Stream.Kind == MediaKind.Video ? prefix.Memory.Length : 64;
                int length = 0;
                foreach (MpegSystemsPacket packet in packets)
                {
                    if (packet.StreamIndex != track.Stream.StreamIndex) { continue; }
                    foreach (MpegPayloadRange range in packet.Ranges)
                    {
                        int count = Math.Min(range.Length, limit - length);
                        await CopyRangeAsync(source, window, range.Offset, prefix.Memory.Slice(length, count), token).ConfigureAwait(false);
                        length += count;
                        if (length == limit) { break; }
                    }
                    if (length == limit) { break; }
                }
                track.ReadPacketMetadata(prefix.Span[..length]);
                track.ReadFrameMetadata(prefix.Span[..length]);
            }
        }

        public StreamMetadata? GetStreamMetadata(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, tracks.Length);
            return tracks[streamIndex].Metadata;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                if (faulted) { throw new InvalidOperationException("The MPEG systems cursor failed during a read."); }
                if (position == packets.Count && !await RefillAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                MediaPacket packet = await ReadEntryAsync(packets[position], cancellationToken).ConfigureAwait(false);
                position++;
                return packet;
            }
            finally { Exit(); }
        }

        protected async ValueTask<MediaPacket> ReadEntryAsync(MpegSystemsPacket entry, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using WritableMediaBuffer destination = allocator.Allocate(entry.Length);
            int offset = 0;
            foreach (MpegPayloadRange range in entry.Ranges)
            {
                await CopyRangeAsync(source, window, range.Offset, destination.Memory.Slice(offset, range.Length), token).ConfigureAwait(false);
                offset += range.Length;
            }
            token.ThrowIfCancellationRequested();
            using MediaBuffer payload = destination.Publish();
            return new(entry.StreamIndex, payload, entry.PresentationTime, entry.DecodeTime, entry.Duration, entry.RandomAccess);
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                packets.Clear();
                window?.Dispose();
                window = null;
                cursor = null;
                ReleaseIndex();
                return ValueTask.CompletedTask;
            }
            finally { Exit(); }
        }

        protected void RequireActive() => ObjectDisposedException.ThrowIf(disposed, this);

        protected virtual void ReleaseIndex() { }

        protected void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent MPEG systems reader operations are not supported.");
            }
        }

        protected void Exit() => Volatile.Write(ref busy, 0);

        public static IRandomAccessByteSource RequireRandomAccess(IByteSource source) =>
            source is IRandomAccessByteSource { Length: not null } random ? random :
                throw new NotSupportedException("MPEG systems demultiplexing requires a known-length random access source.");
    }
}
