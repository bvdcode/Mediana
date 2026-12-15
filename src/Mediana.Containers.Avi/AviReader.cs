// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    /// <summary>Indexed RIFF/AVI and OpenDML reader. Borrows the source and allocator.
    /// Packet access validates the addressed chunk before publishing its payload.</summary>
    public partial class AviReader : IIndexedPacketTimingReader, IIndexedPresentationTimingReader, IIndexedPacketRangeReader,
        IIndexedDecodeTimingReader
    {
        private const uint Riff = 0x46464952;
        private const uint List = 0x5453494c;
        private const uint Avi = 0x20495641;
        private const uint Avix = 0x58495641;
        private const uint Movi = 0x69766f6d;
        private const uint Hdrl = 0x6c726468;
        private const uint Strl = 0x6c727473;
        private const uint Idx1 = 0x31786469;
        private const uint Junk = 0x4b4e554a;
        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly AviReadOptions options;
        private readonly WritableMediaBuffer scratch;
        private readonly List<AviTrack> tracks = [];
        private readonly List<AviChunk> movies = [];
        private readonly List<(AviChunk Index, AviChunk Movie, AviChunk? FirstChild)> oldIndexes = [];
        private long sourceLength;
        private bool disposed;
        private bool faulted;
        private int busy;

        private AviReader(IRandomAccessByteSource source, MediaBufferAllocator allocator, AviReadOptions options)
        {
            this.source = source;
            this.allocator = allocator;
            this.options = options;
            scratch = allocator.Allocate(4096);
        }

        public ContainerInfo Info { get; private set; } = null!;
        public IReadOnlyList<EncodedStreamInfo> Streams { get; private set; } = [];

        public static ValueTask<AviReader> OpenAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) => OpenAsync(source, allocator, new(), null, cancellationToken);

        internal static async ValueTask<AviReader> OpenAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            AviReadOptions options, ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            AviReader reader = new(source, allocator, options);
            bool opened = false;
            try
            {
                await reader.InitializeAsync(selection, cancellationToken).ConfigureAwait(false);
                opened = true;
                return reader;
            }
            finally { if (!opened) { await reader.DisposeAsync().ConfigureAwait(false); } }
        }

        public long GetPacketCount(int streamIndex)
        {
            EnsureReadable();
            return Track(streamIndex).Packets.Count;
        }

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            EnsureReadable();
            cancellationToken.ThrowIfCancellationRequested();
            AviTrack track = Track(streamIndex);
            return PacketTiming(track, track.Packets[packetIndex]);
        }

        private static ContainerPacketTiming PacketTiming(AviTrack track, in AviPacketEntry entry)
        {
            MediaTimestamp time = DecodeTime(track, entry);
            MediaTimestamp? presentation = entry.PresentationTime is long ticks
                ? new(ticks, track.PresentationClock)
                : track.PresentsInPacketOrder ? time : null;
            return new(presentation, time, new(entry.Duration, track.Stream.TimeBase), entry.KeyFrame);
        }

        public MediaTimestamp? GetDecodeTime(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            EnsureReadable();
            cancellationToken.ThrowIfCancellationRequested();
            AviTrack track = Track(streamIndex);
            return DecodeTime(track, track.Packets[packetIndex]);
        }

        private static MediaTimestamp DecodeTime(AviTrack track, in AviPacketEntry entry) =>
            new(checked(entry.Time - track.DecodeTimeLead), track.Stream.TimeBase);

        public MediaDuration? GetPresentationDuration(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            EnsureReadable(); cancellationToken.ThrowIfCancellationRequested();
            AviTrack track = Track(streamIndex); AviPacketEntry entry = track.Packets[packetIndex];
            if (entry.PresentationTime is not null)
            { return entry.PresentationDuration is long ticks ? new(ticks, track.PresentationClock) : null; }
            return new(entry.Duration, track.Stream.TimeBase);
        }

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default)
        {
            EnsureReadable();
            AviTrack track = Track(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, track.Packets.Count);
            target.TimeBase.Validate();
            long low = FindDecodeOrderUpperBound(track, target, beforePacketIndex, cancellationToken);
            ContainerSeekPoint? result = null;
            for (long index = low - 1; index >= 0; index--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AviPacketEntry entry = track.Packets[index];
                MediaTimestamp presentation = PresentationTime(track, entry);
                if (entry.KeyFrame && presentation.CompareTo(target) <= 0)
                {
                    result = new(streamIndex, index, presentation);
                    break;
                }
            }
            for (long index = low; index < beforePacketIndex; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AviPacketEntry entry = track.Packets[index];
                if (!entry.KeyFrame) { continue; }
                MediaTimestamp presentation = PresentationTime(track, entry);
                if (presentation.CompareTo(target) > 0) { break; }
                result = new(streamIndex, index, presentation);
            }
            if (result is null && beforePacketIndex != 0 && track.Packets[0].KeyFrame &&
                PresentationTime(track, track.Packets[0]).CompareTo(target) > 0)
            {
                return new(streamIndex, 0, PresentationTime(track, track.Packets[0]));
            }
            return result;
        }

        private static long FindDecodeOrderUpperBound(AviTrack track, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken)
        {
            long low = 0;
            long high = beforePacketIndex;
            while (low < high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long middle = low + (high - low) / 2;
                if (new MediaTimestamp(track.Packets[middle].Time, track.Stream.TimeBase).CompareTo(target) <= 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }

        private static MediaTimestamp PresentationTime(AviTrack track, AviPacketEntry entry) =>
            entry.PresentationTime is long ticks ? new(ticks, track.PresentationClock) : new(entry.Time, track.Stream.TimeBase);

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureReadable();
                cancellationToken.ThrowIfCancellationRequested();
                AviTrack? next = null;
                foreach (AviTrack track in tracks)
                {
                    if (track.Cursor < track.Packets.Count && (next is null || track.Packets[track.Cursor].Offset < next.Packets[next.Cursor].Offset))
                    {
                        next = track;
                    }
                }
                if (next is null) { succeeded = true; return null; }
                MediaPacket packet = await ReadPacketCoreAsync(next, next.Cursor, cancellationToken).ConfigureAwait(false);
                next.Cursor++;
                succeeded = true;
                return packet;
            }
            finally { if (!succeeded) { faulted = true; } Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureReadable();
                cancellationToken.ThrowIfCancellationRequested();
                return await ReadPacketCoreAsync(Track(streamIndex), packetIndex, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                faulted = true;
                throw;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private async ValueTask<MediaPacket> ReadPacketCoreAsync(AviTrack track, long packetIndex, CancellationToken cancellationToken)
        {
            AviPacketEntry entry = track.Packets[packetIndex];
            if (!track.ChunkHeadersVerified && entry.SourceChunkIndex is null)
            {
                await ValidatePacketExtentAsync(entry, cancellationToken).ConfigureAwait(false);
            }
            using WritableMediaBuffer storage = allocator.AllocateForOverwrite(entry.Length);
            await ReadPacketBytesAsync(track, entry, 0, storage.Memory, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ContainerPacketTiming timing = PacketTiming(track, entry);
            return new(track.Stream.StreamIndex, storage, entry.Length, timing.PresentationTime, entry.KeyFrame,
                timing.DecodeTime, timing.Duration);
        }

        private ValueTask ReadPacketBytesAsync(AviTrack track, in AviPacketEntry entry, int offset, Memory<byte> target,
            CancellationToken cancellationToken)
        {
            if (entry.SourceChunkIndex is long index)
            {
                AviPacketIndex chunks = track.AudioChunks ?? throw new InvalidOperationException("The AVI audio chunk index is missing.");
                int start = checked((int)(entry.Offset - chunks[index].Offset) + offset);
                return ReadAudioBytesAsync(chunks, index, start, target, cancellationToken);
            }
            return source.ReadExactlyAtAsync(checked(entry.Offset + offset), target, cancellationToken);
        }

        private async ValueTask ValidatePacketExtentAsync(AviPacketEntry entry, CancellationToken cancellationToken)
        {
            AviChunk chunk = await ReadChunkAsync(entry.ChunkDataOffset - 8, sourceLength, cancellationToken).ConfigureAwait(false);
            if (chunk.Id != entry.ChunkId || chunk.Length != entry.ChunkLength)
            {
                throw new InvalidDataException("The AVI packet index disagrees with its data chunk.");
            }
            if (entry.Offset < chunk.Data || entry.Offset > chunk.End || entry.Length <= 0 || entry.Length > chunk.End - entry.Offset)
            {
                throw new InvalidDataException("The AVI access unit exceeds its indexed data chunk.");
            }
        }

        private AviTrack Track(int index)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, tracks.Count);
            return tracks[index];
        }

        private async ValueTask<AviChunk> ReadChunkAsync(long offset, long parentEnd, CancellationToken cancellationToken)
        {
            if (offset < 0 || parentEnd - offset < 8 || parentEnd > sourceLength)
            {
                throw new InvalidDataException("An AVI chunk header exceeds its containing extent.");
            }
            await ReadHeaderAsync(offset, scratch.Memory[..8], cancellationToken).ConfigureAwait(false);
            AviChunk chunk = ParseChunkHeader(scratch.Span, offset);
            if (chunk.Next > parentEnd) { throw new InvalidDataException("An AVI chunk exceeds its containing extent."); }
            return chunk;
        }

        private static AviChunk ParseChunkHeader(ReadOnlySpan<byte> header, long offset) =>
            new(BinaryPrimitives.ReadUInt32LittleEndian(header), offset, BinaryPrimitives.ReadUInt32LittleEndian(header[4..]));

        private async ValueTask<uint> ReadListTypeAsync(AviChunk chunk, CancellationToken cancellationToken) =>
            (await ReadListHeaderAsync(chunk, false, cancellationToken).ConfigureAwait(false)).Type;

        private async ValueTask<(uint Type, AviChunk? FirstChild)> ReadListHeaderAsync(AviChunk chunk,
            bool includeFirstChild, CancellationToken cancellationToken)
        {
            if (chunk.Length < 4) { throw new InvalidDataException("An AVI list is missing its type."); }
            int length = includeFirstChild && chunk.Length >= 12 ? 12 : 4;
            await ReadHeaderAsync(chunk.Data, scratch.Memory[..length], cancellationToken).ConfigureAwait(false);
            AviChunk? child = length == 12 ? ParseChunkHeader(scratch.Span[4..], chunk.Data + 4) : null;
            return (BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span), child);
        }

        private void EnsureReadable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The AVI reader has failed and must be disposed."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { throw new InvalidOperationException("Concurrent AVI reader operations are not supported."); }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    foreach (AviTrack track in tracks) { track.Dispose(); }
                    scratch.Dispose();
                }
            }
            finally { Volatile.Write(ref busy, 0); }
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
